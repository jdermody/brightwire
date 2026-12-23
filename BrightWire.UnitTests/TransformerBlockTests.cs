using System;
using System.Linq;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Node;
using BrightWire.ExecutionGraph.Activation;
using BrightWire.ExecutionGraph.Helper;
using BrightWire.ExecutionGraph.Node.Attention;
using BrightWire.ExecutionGraph.Node.Gate;
using BrightWire.ExecutionGraph.Node.Input;
using BrightWire.ExecutionGraph.Node.Layer;
using BrightWire.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Tests for the assembled transformer block (Phase 4): the <c>AddTransformerBlock</c> WireBuilder
    /// sugar composes a size-preserving pre-LN block, a full forward pass produces finite output of the
    /// correct shape, the end-to-end input gradient matches a central-difference numerical gradient
    /// (proving every layer and both residual paths contribute), and the block graph round-trips through
    /// serialisation.
    /// </summary>
    public class TransformerBlockTests : CpuBase
    {
        readonly GraphFactory _factory;

        public TransformerBlockTests() => _factory = new GraphFactory(_cpu);

        // Modest-scale block-mode input: blockSize rows (positions) x dModel columns
        static IMatrix<float> CreateInput(LinearAlgebraProvider<float> lap, uint blockSize = 4, uint dModel = 8) =>
            lap.CreateMatrix(blockSize, dModel, (i, j) => 0.05f * (i + 1) * (j + 2));

        static float Sum(IMatrix<float> m)
        {
            float s = 0;
            for (uint i = 0; i < m.RowCount; i++)
                for (uint j = 0; j < m.ColumnCount; j++)
                    s += m[i, j];
            return s;
        }

        /// <summary>
        /// Seeds the block with a LayerNorm (which has a valid backprop, so the chain can be driven and
        /// backpropagated through <see cref="TestingContext"/>), then composes the transformer block.
        /// Returns the seed (entry) node and the builder.
        /// </summary>
        /// <remarks>
        /// Every weight-bearing node is built under a fresh <see cref="DeterministicWeightInit"/> pushed
        /// onto the factory's property stack, so two <c>BuildBlock</c> calls produce bit-identical weights.
        /// The numerical-gradient test rebuilds the block for its +/- perturbations; with the factory's
        /// shared-RNG Gaussian init those rebuilds drew different weights and the check passed only by
        /// luck. The seed LayerNorm is identity-initialised directly (no weight init involved).
        /// </remarks>
        (NodeBase Seed, WireBuilder Builder) BuildBlock(uint dModel, uint numHeads, string? name = null)
        {
            var seed = new LayerNorm(_cpu, dModel, _factory.CreateWeightUpdater, "seed");
            var builder = new WireBuilder(_factory, dModel, seed);

            void WithFreshInit(Action add)
            {
                _factory.PushPropertySet(ps => ps.WeightInitialisation = new DeterministicWeightInit(_cpu));
                try { add(); }
                finally { _factory.PopPropertyStack(); }
            }
            WithFreshInit(() => builder.AddTransformerBlock(numHeads, 4, true, name: name ?? "blk"));
            return (seed, builder);
        }

        [Fact]
        public void StackedSamplesAreIsolatedWhenBlockSizeIsSet()
        {
            // With blockSize > 0 the attention mask is block-diagonal, so a sample's rows must be
            // identical whether it is run alone or stacked underneath another sample (the second
            // sample would otherwise attend to the first). This exercises AddTransformerBlock's
            // blockSize threading end-to-end, not just at the MHSA level.
            const uint blockSize = 4, dModel = 8, numHeads = 2;
            // Rows must differ in shape, not just scale: the seed LayerNorm normalises each row, so
            // any row that is affine in j (a_i + b_i*j) normalises to the same vector regardless of
            // a_i and b_i, collapsing all rows to one and making attention input-independent. The
            // j*j term makes row shape genuinely vary with i.
            var sampleA = _cpu.CreateMatrix(blockSize, dModel, (i, j) => 0.03f * (i + 1) + 0.02f * j * (i + 2) + 0.01f * j * j * (i + 1));
            var sampleB = _cpu.CreateMatrix(blockSize, dModel, (i, j) => 0.05f * (i + 1) + 0.03f * j * (i + 3) + 0.015f * j * j * (i + 1));
            var stacked = _cpu.CreateMatrix(blockSize * 2, dModel, (i, j) =>
                i < blockSize ? sampleA[i, j] : sampleB[i - blockSize, j]);

            NodeBase BuildSeed(uint bs)
            {
                // Built manually (not via AddTransformerBlock) so the weights are deterministic:
                // the factory's Gaussian init draws from a shared RNG, so two builds would differ.
                // A fresh DeterministicWeightInit per node reproduces the same weights each build.
                var seed = new LayerNorm(_cpu, dModel, _factory.CreateWeightUpdater, "seed");
                var init = () => new DeterministicWeightInit(_cpu);
                var ln1 = new LayerNorm(_cpu, dModel, _factory.CreateWeightUpdater, "ln1");
                var mha = new MultiHeadSelfAttention(_cpu, dModel, numHeads, init(), _factory.CreateWeightUpdater, causal: true, bs, "mha");
                var ln2 = new LayerNorm(_cpu, dModel, _factory.CreateWeightUpdater, "ln2");
                var upWeight = init().CreateWeight(dModel, 4 * dModel);
                var up = new FeedForward(dModel, 4 * dModel, _cpu.CreateVector(4 * dModel, _ => 0f), upWeight, _factory.CreateWeightUpdater(upWeight), "up");
                var downWeight = init().CreateWeight(4 * dModel, dModel);
                var down = new FeedForward(4 * dModel, dModel, _cpu.CreateVector(dModel, _ => 0f), downWeight, _factory.CreateWeightUpdater(downWeight), "down");
                var lnf = new LayerNorm(_cpu, dModel, _factory.CreateWeightUpdater, "lnf");
                var cap1 = new ResidualCapture("blk/attn", "attn_cap");
                var add1 = new ResidualAdd("blk/attn", "attn_add");
                var cap2 = new ResidualCapture("blk/ffn", "ffn_cap");
                var add2 = new ResidualAdd("blk/ffn", "ffn_add");
                var gelu = new Gelu("gelu");

                seed.Output.Add(new WireToNode(cap1));
                cap1.Output.Add(new WireToNode(ln1));
                ln1.Output.Add(new WireToNode(mha));
                mha.Output.Add(new WireToNode(add1));
                add1.Output.Add(new WireToNode(cap2));
                cap2.Output.Add(new WireToNode(ln2));
                ln2.Output.Add(new WireToNode(up));
                up.Output.Add(new WireToNode(gelu));
                gelu.Output.Add(new WireToNode(down));
                down.Output.Add(new WireToNode(add2));
                add2.Output.Add(new WireToNode(lnf));
                return seed;
            }

            // One graph for both runs: the deterministic init reproduces the same weights each build,
            // and the graph is stateless in forward (re-running it also exercises the TakeData stash
            // removal). Assert at the MHSA stage (forward history index 3: seed, cap, ln1, mha) - the
            // block output is washed through the FFN + lnf, which can attenuate the leak below any
            // useful threshold.
            IMatrix<float> AttentionOutput(NodeBase seed, IMatrix<float> input)
            {
                var context = new TestingContext(_cpu);
                seed.Forward(input.AsGraphData(), context);
                context.Forward[3].Item1.Source.Name.Should().Be("mha");
                return context.Forward[3].Item1.Data.GetMatrix();
            }

            var seed = BuildSeed(blockSize);
            var alone = AttentionOutput(seed, sampleA);
            var stackedOut = AttentionOutput(seed, stacked);

            // Sample A occupies rows 0..blockSize-1 of the stack.
            for (uint i = 0; i < blockSize; i++)
                for (uint j = 0; j < dModel; j++)
                    alone[i, j].Should().BeApproximately(stackedOut[i, j], 1e-5f,
                        $"sample A row {i} must be isolated from sample B when blockSize is set");

            // Control: with blockSize == 0 the global causal mask lets sample B (the lower block)
            // attend to sample A above it, so B's rows must differ from B run alone - proving the
            // isolation above comes from blockSize. The leak is small (attention to A's rows is
            // diluted across the block), so use a threshold well below the observed effect.
            var unmaskedSeed = BuildSeed(0);
            var unmaskedBAlone = AttentionOutput(unmaskedSeed, sampleB);
            var unmasked = AttentionOutput(unmaskedSeed, stacked);
            float maxDiff = 0;
            for (uint i = 0; i < blockSize; i++)
                for (uint j = 0; j < dModel; j++)
                    maxDiff = Math.Max(maxDiff, Math.Abs(unmaskedBAlone[i, j] - unmasked[blockSize + i, j]));
            maxDiff.Should().BeGreaterThan(1e-4f,
                $"without blockSize the second sample must attend to the first (max diff {maxDiff:G6})");
        }

        IMatrix<float> Forward(NodeBase seed, IMatrix<float> input, out TestingContext context)
        {
            context = new TestingContext(_cpu);
            seed.Forward(input.AsGraphData(), context);
            return context.Forward[^1].Item1.Data.GetMatrix();
        }

        [Fact]
        public void BlockIsSizePreservingAndComposesExpectedNodes()
        {
            const uint dModel = 8, numHeads = 2;
            var builder = new WireBuilder(_factory, dModel, new FlowThrough("in"));
            builder.AddTransformerBlock(numHeads, 4, true, name: "blk");

            // The block must not change the signal width
            builder.CurrentSize.Should().Be(dModel, "a transformer block is size-preserving");
            builder.LastNode.Should().NotBeNull();

            // Every named stage of the pre-LN block must be present
            foreach (var part in new[] { "blk_ln1", "blk_mha", "blk_ln2", "blk_gelu", "blk_lnf",
                                         "blk_attn_cap", "blk_attn_add", "blk_ffn_cap", "blk_ffn_add" })
                builder.Find(part).Should().NotBeNull($"the block must contain the '{part}' node");
        }

        [Fact]
        public void ForwardProducesFiniteOutputOfExpectedShape()
        {
            const uint blockSize = 5, dModel = 8, numHeads = 2;
            var input = CreateInput(_cpu, blockSize, dModel);
            var (seed, _) = BuildBlock(dModel, numHeads);

            var output = Forward(seed, input, out _);

            output.RowCount.Should().Be(blockSize, "the block preserves the sequence length (rows)");
            output.ColumnCount.Should().Be(dModel, "the block preserves the model dimension (columns)");
            for (uint i = 0; i < blockSize; i++)
                for (uint j = 0; j < dModel; j++)
                    float.IsFinite(output[i, j]).Should().BeTrue($"output[{i},{j}] must be finite");
        }

        [Fact]
        public void InputGradientMatchesNumerical_ThroughBlock()
        {
            const uint blockSize = 3, dModel = 6, numHeads = 2;
            var input = CreateInput(_cpu, blockSize, dModel);
            const float eps = 1e-3f;

            // Analytic: forward, then thread the backprops in reverse execution order. TestingContext does
            // not walk the ExecutionNode graph, so we recurse by hand: each node's backprop returns the
            // signal to feed its upstream (previous) node. Threading through the seed yields dL/d(input).
            var (seed, _) = BuildBlock(dModel, numHeads);
            var context = new TestingContext(_cpu);
            seed.Forward(input.AsGraphData(), context);
            var forward = context.Forward;
            var ones = _cpu.CreateMatrix(blockSize, dModel, (_, _) => 1f);

            IGraphData signal = ones.AsGraphData();
            for (var i = forward.Count - 1; i >= 0; i--) {
                var (_, backProp) = forward[i];
                var parent = i > 0 ? forward[i - 1].Item1.Source : null;
                signal = backProp.Backward(signal, context, parent is null ? [] : [parent]).First().Signal;
            }
            var analytic = signal.GetMatrix();

            // Numerical: central differences of sum(forward(input))
            float maxDiff = 0;
            for (uint i = 0; i < blockSize; i++) {
                for (uint j = 0; j < dModel; j++) {
                    var plus = Perturb(input, i, j, +eps);
                    var minus = Perturb(input, i, j, -eps);
                    var (s1, _) = BuildBlock(dModel, numHeads);
                    var (s2, _) = BuildBlock(dModel, numHeads);
                    var lossPlus = Sum(Forward(s1, plus, out _));
                    var lossMinus = Sum(Forward(s2, minus, out _));
                    var numeric = (lossPlus - lossMinus) / (2f * eps);
                    var diff = Math.Abs(analytic[i, j] - numeric);
                    if (diff > maxDiff) maxDiff = diff;
                }
            }

            maxDiff.Should().BeLessThan(1e-2f,
                $"the analytic block input gradient must match the numerical gradient (max diff {maxDiff:G6})");
        }

        [Fact]
        public void TwoStackedBlocksComposeAndRoundTrip()
        {
            // N-layer models: two AddTransformerBlock calls with distinct prefixes must compose into
            // one linear chain (distinct residual slots, no stash collision) and survive serialisation.
            const uint blockSize = 4, dModel = 8, numHeads = 2;
            var input = CreateInput(_cpu, blockSize, dModel);
            var seed = new LayerNorm(_cpu, dModel, _factory.CreateWeightUpdater, "seed");
            var builder = new WireBuilder(_factory, dModel, seed);

            void WithFreshInit(Action add)
            {
                _factory.PushPropertySet(ps => ps.WeightInitialisation = new DeterministicWeightInit(_cpu));
                try { add(); }
                finally { _factory.PopPropertyStack(); }
            }
            WithFreshInit(() => builder.AddTransformerBlock(numHeads, 4, true, name: "layer1"));
            WithFreshInit(() => builder.AddTransformerBlock(numHeads, 4, true, name: "layer2"));

            builder.CurrentSize.Should().Be(dModel, "stacked blocks are size-preserving");
            foreach (var part in new[] { "layer1_mha", "layer1_lnf", "layer2_mha", "layer2_lnf" })
                builder.Find(part).Should().NotBeNull($"the stacked graph must contain '{part}'");

            var original = Forward(seed, input, out _);
            original.RowCount.Should().Be(blockSize);
            original.ColumnCount.Should().Be(dModel);
            for (uint i = 0; i < blockSize; i++)
                for (uint j = 0; j < dModel; j++)
                    float.IsFinite(original[i, j]).Should().BeTrue($"stacked output[{i},{j}] must be finite");

            var restored = _factory.CreateFrom(seed.GetGraph("stacked"));
            var output = Forward(restored, input, out _);
            for (uint i = 0; i < blockSize; i++)
                for (uint j = 0; j < dModel; j++)
                    output[i, j].Should().BeApproximately(original[i, j], 1e-4f,
                        $"restored stacked output[{i},{j}] must match the original");
        }

        [Fact]
        public void SerialisationRoundTripPreservesBlockOutput()
        {
            const uint blockSize = 4, dModel = 8, numHeads = 2;
            var input = CreateInput(_cpu, blockSize, dModel);
            var (seed, _) = BuildBlock(dModel, numHeads);
            var original = Forward(seed, input, out _);

            var model = seed.GetGraph("block");
            model.Should().NotBeNull();

            var restored = _factory.CreateFrom(model);
            var output = Forward(restored, input, out _);

            for (uint i = 0; i < blockSize; i++)
                for (uint j = 0; j < dModel; j++)
                    output[i, j].Should().BeApproximately(original[i, j], 1e-4f,
                        $"restored block output[{i},{j}] must match the original");
        }

        IMatrix<float> Perturb(IMatrix<float> input, uint i, uint j, float delta) =>
            _cpu.CreateMatrix(input.RowCount, input.ColumnCount, (a, b) => (a == i && b == j) ? input[a, b] + delta : input[a, b]);
    }
}
