using System;
using System.Linq;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Node;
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
        (NodeBase Seed, WireBuilder Builder) BuildBlock(uint dModel, uint numHeads, string? name = null)
        {
            var seed = new LayerNorm(_cpu, dModel, _factory.CreateWeightUpdater, "seed");
            var builder = new WireBuilder(_factory, dModel, seed);
            builder.AddTransformerBlock(numHeads, 4, true, name: name ?? "blk");
            return (seed, builder);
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
