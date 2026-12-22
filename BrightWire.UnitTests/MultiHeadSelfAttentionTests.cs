using System;
using System.Collections.Generic;
using System.Linq;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Node;
using BrightWire.ExecutionGraph.Node.Attention;
using BrightWire.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Tests for the transformer-style attention nodes: causal masking semantics, numeric gradient
    /// checks (input gradients via <see cref="GradientCheck"/>, weight gradients via central differences
    /// against the recorded AddError deltas), single-head equivalence with <see cref="SelfAttention"/>,
    /// and serialisation round-trips.
    /// </summary>
    public class MultiHeadSelfAttentionTests : CpuBase
    {
        readonly GraphFactory _factory;

        public MultiHeadSelfAttentionTests() => _factory = new GraphFactory(_cpu);

        // Modest-scale inputs keep the softmax well-conditioned so numeric gradients are meaningful
        static IMatrix<float> CreateInput(LinearAlgebraProvider<float> lap, uint seq = 4, uint dModel = 8) =>
            lap.CreateMatrix(seq, dModel, (i, j) => 0.05f * (i + 1) * (j + 2));

        static float Sum(IMatrix<float> matrix)
        {
            float sum = 0;
            for (uint i = 0; i < matrix.RowCount; i++)
                for (uint j = 0; j < matrix.ColumnCount; j++)
                    sum += matrix[i, j];
            return sum;
        }

        NodeBase CreateMultiHead(uint dModel = 8, uint numHeads = 2, bool causal = true, (int Call, uint Row, uint Col, float Delta)? perturbation = null) =>
            new MultiHeadSelfAttention(_cpu, dModel, numHeads, new DeterministicWeightInit(_cpu, perturbation), _factory.CreateWeightUpdater, causal, name: "mha");

        NodeBase CreateSelf(uint inputSize = 8, uint attentionSize = 8, (int Call, uint Row, uint Col, float Delta)? perturbation = null) =>
            new SelfAttention(_cpu, inputSize, attentionSize, new DeterministicWeightInit(_cpu, perturbation), _factory.CreateWeightUpdater, "sa");

        IMatrix<float> Forward(NodeBase node, IMatrix<float> input)
        {
            var context = new TestingContext(_cpu);
            node.Forward(input.AsGraphData(), context);
            return context.Forward[0].Item1.Data.GetMatrix();
        }

        /// <summary>
        /// Runs forward then backward with an all-ones error signal (equivalent to differentiating the
        /// sum of the outputs) and returns the weight gradients recorded via AddError, keyed by error type.
        /// The caller owns the returned gradient matrices.
        /// </summary>
        Dictionary<NodeErrorType, IMatrix<float>> AnalyticWeightGradients(NodeBase node, IMatrix<float> input)
        {
            var context = new TestingContext(_cpu);
            node.Forward(input.AsGraphData(), context);
            var (history, backProp) = context.Forward[0];
            var output = history.Data.GetMatrix();
            var ones = _cpu.CreateMatrix(output.RowCount, output.ColumnCount, (_, _) => 1f);
            backProp.Backward(ones.AsGraphData(), context, [node]).First();
            var ret = new Dictionary<NodeErrorType, IMatrix<float>>();
            foreach (var (errorType, error) in ((MockLearningContext)context.LearningContext).Errors)
                ret[errorType] = (IMatrix<float>)error;
            return ret;
        }

        /// <summary>
        /// Central-difference numeric gradient of sum(forward(input)) with respect to one element of the
        /// weight matrix produced by the <paramref name="call"/>-th CreateWeight invocation of the node.
        /// </summary>
        float NumericWeightGradient(Func<int, uint, uint, float, NodeBase> nodeFactory, IMatrix<float> input, int call, uint row, uint col, float eps = 1e-2f)
        {
            float Loss(float delta) => Sum(Forward(nodeFactory(call, row, col, delta), input));
            return (Loss(eps) - Loss(-eps)) / (2 * eps);
        }

        [Fact]
        public void ForwardProducesFiniteOutputOfExpectedShape()
        {
            const uint seq = 5, dModel = 8, numHeads = 2;
            var input = CreateInput(_cpu, seq, dModel);

            var output = Forward(CreateMultiHead(dModel, numHeads, true), input);

            output.RowCount.Should().Be(seq);
            output.ColumnCount.Should().Be(dModel);
            for (uint i = 0; i < seq; i++)
                for (uint j = 0; j < dModel; j++)
                    float.IsFinite(output[i, j]).Should().BeTrue($"output[{i},{j}] must be finite - the causal mask must not produce NaN or infinity");
        }

        [Fact]
        public void CausalMaskPreventsFutureAttention()
        {
            const uint seq = 5, dModel = 8, numHeads = 2, perturbRow = 3;
            var input = CreateInput(_cpu, seq, dModel);
            var perturbed = _cpu.CreateMatrix(seq, dModel, (i, j) => i == perturbRow ? input[i, j] + 10f : input[i, j]);

            // Causal: outputs at rows strictly before the perturbed row must not change at all -
            // masked scores softmax to exactly zero weight, so future rows cannot influence the past.
            var causalOut = Forward(CreateMultiHead(dModel, numHeads, true), input);
            var causalPerturbed = Forward(CreateMultiHead(dModel, numHeads, true), perturbed);
            for (uint i = 0; i < perturbRow; i++)
                for (uint j = 0; j < dModel; j++)
                    causalOut[i, j].Should().BeApproximately(causalPerturbed[i, j], 1e-5f,
                        $"causal output row {i} must not depend on perturbed input row {perturbRow}");

            // Sanity: the perturbation must actually propagate to rows at/after the perturbed row.
            var propagated = false;
            for (uint i = perturbRow; i < seq && !propagated; i++) {
                for (uint j = 0; j < dModel; j++) {
                    if (Math.Abs(causalOut[i, j] - causalPerturbed[i, j]) > 1e-3f) {
                        propagated = true;
                        break;
                    }
                }
            }
            propagated.Should().BeTrue("the perturbed row must influence outputs at and after its own position");

            // Contrast: without the mask, position 0 attends over the whole sequence and MUST see the perturbation.
            var globalOut = Forward(CreateMultiHead(dModel, numHeads, false), input);
            var globalPerturbed = Forward(CreateMultiHead(dModel, numHeads, false), perturbed);
            var row0Changed = false;
            for (uint j = 0; j < dModel; j++) {
                if (Math.Abs(globalOut[0, j] - globalPerturbed[0, j]) > 1e-3f) {
                    row0Changed = true;
                    break;
                }
            }
            row0Changed.Should().BeTrue("non-causal attention must let position 0 see the perturbed row");
        }

        [Fact]
        public void BlockDiagonalMaskPreventsCrossSampleLeakage()
        {
            const uint blockSize = 4, dModel = 8, numHeads = 2;

            // Two distinct samples built deterministically
            var sampleA = _cpu.CreateMatrix(blockSize, dModel, (i, j) => 0.05f * (i + 1) * (j + 2));
            var sampleB = _cpu.CreateMatrix(blockSize, dModel, (i, j) => 0.07f * (i + 3) * (j + 5));

            // Stacked: A on top, B below (2*blockSize rows total)
            var stacked = _cpu.CreateMatrix(blockSize * 2, dModel, (i, j) =>
                i < blockSize ? sampleA[i, j] : sampleB[i - blockSize, j]);

            MultiHeadSelfAttention BlockMasked(uint bs) =>
                new MultiHeadSelfAttention(_cpu, dModel, numHeads, new DeterministicWeightInit(_cpu), _factory.CreateWeightUpdater, causal: true, bs, "mha");
            MultiHeadSelfAttention GlobalMasked() =>
                new MultiHeadSelfAttention(_cpu, dModel, numHeads, new DeterministicWeightInit(_cpu), _factory.CreateWeightUpdater, causal: true, 0, "mha");

            // With the block-diagonal mask, sample A's output rows must be identical whether A is
            // processed alone or stacked with B (B is after A, so even a global mask wouldn't let A see B,
            // but B's rows still exist in the score matrix and a buggy mask could leak).
            var alone = Forward(BlockMasked(blockSize), sampleA);
            var stackedOut = Forward(BlockMasked(blockSize), stacked);

            for (uint i = 0; i < blockSize; i++)
                for (uint j = 0; j < dModel; j++)
                    alone[i, j].Should().BeApproximately(stackedOut[i, j], 1e-5f,
                        $"sample A row {i} must be identical alone vs stacked (block-diagonal mask isolates samples)");

            // Now stack B on top, A below. With a GLOBAL causal mask, A's rows (blockSize..2*blockSize-1)
            // can attend to B's rows (0..blockSize-1) because they are "earlier" globally. With the
            // block-diagonal mask they cannot. So the global-mask output for A must differ from alone.
            var baStacked = _cpu.CreateMatrix(blockSize * 2, dModel, (i, j) =>
                i < blockSize ? sampleB[i, j] : sampleA[i - blockSize, j]);

            var globalOut = Forward(GlobalMasked(), baStacked);
            var blockOut = Forward(BlockMasked(blockSize), baStacked);

            // Block-diagonal: A's rows in the stacked output must still match alone
            for (uint i = 0; i < blockSize; i++)
                for (uint j = 0; j < dModel; j++)
                    alone[i, j].Should().BeApproximately(blockOut[blockSize + i, j], 1e-5f,
                        $"block-diagonal: sample A row {i} must be isolated even when B precedes it in the stack");

            // Global: A's rows must differ from alone (B leaks into A's attention)
            var leaked = false;
            for (uint i = 0; i < blockSize && !leaked; i++)
                for (uint j = 0; j < dModel; j++) {
                    if (Math.Abs(alone[i, j] - globalOut[blockSize + i, j]) > 1e-3f) {
                        leaked = true;
                        break;
                    }
                }
            leaked.Should().BeTrue("global causal mask must let a later sample attend to an earlier one (confirming the block-diagonal mask is what provides isolation)");
        }

        [Fact]
        public void MultiHeadInputGradientMatchesNumerical_Causal()
        {
            var input = CreateInput(_cpu, 4, 8);
            GradientCheck.AssertMatchesNumerical(_cpu, () => CreateMultiHead(8, 2, true), input);
        }

        [Fact]
        public void MultiHeadInputGradientMatchesNumerical_NonCausal()
        {
            var input = CreateInput(_cpu, 4, 8);
            GradientCheck.AssertMatchesNumerical(_cpu, () => CreateMultiHead(8, 2, false), input);
        }

        [Fact]
        public void SelfAttentionInputGradientMatchesNumerical()
        {
            var input = CreateInput(_cpu, 4, 8);
            GradientCheck.AssertMatchesNumerical(_cpu, () => CreateSelf(8, 8), input);
        }

        [Fact]
        public void MultiHeadWeightGradientsMatchNumerical()
        {
            const uint seq = 4, dModel = 8, numHeads = 2;
            var input = CreateInput(_cpu, seq, dModel);

            // Analytic: one forward+backward with an all-ones error signal (loss = sum of outputs),
            // capturing the AddError deltas. CreateWeight call order is Wq, Wk, Wv, Wo (calls 0..3).
            var node = CreateMultiHead(dModel, numHeads, true);
            var gradients = AnalyticWeightGradients(node, input);

            var expected = new (NodeErrorType Type, int Call)[] {
                (NodeErrorType.SelfAttentionQ, 0),
                (NodeErrorType.SelfAttentionK, 1),
                (NodeErrorType.SelfAttentionV, 2),
                (NodeErrorType.SelfAttentionO, 3),
            };

            foreach (var (type, call) in expected) {
                gradients.Should().ContainKey(type, $"{type} must be reported for weight updates");
                var analytic = gradients[type];
                analytic.RowCount.Should().Be(dModel);
                analytic.ColumnCount.Should().Be(dModel);

                // Spot-check three positions per matrix: corner, middle, and an off-diagonal element
                foreach (var (row, col) in new[] { (0u, 0u), (dModel / 2, dModel / 2 + 1), (dModel - 1, 0u) }) {
                    var numeric = NumericWeightGradient(
                        (c, r, co, delta) => CreateMultiHead(dModel, numHeads, true, (c, r, co, delta)),
                        input, call, row, col);
                    analytic[row, col].Should().BeApproximately(numeric, 5e-2f,
                        $"dLoss/dW[{row},{col}] for {type}: analytic vs central-difference numeric");
                }
            }
        }

        [Fact]
        public void SelfAttentionWeightGradientsMatchNumerical()
        {
            // Non-square input/attention sizes: the pre-refactor node stored Wq transposed, which only
            // worked when inputSize == attentionSize. This test would have thrown "Matrix sizes do not
            // agree" before the orientation fix.
            const uint seq = 4, inputSize = 6, attentionSize = 4;
            var input = CreateInput(_cpu, seq, inputSize);

            var node = CreateSelf(inputSize, attentionSize);
            var gradients = AnalyticWeightGradients(node, input);

            var expected = new (NodeErrorType Type, int Call)[] {
                (NodeErrorType.SelfAttentionQ, 0),
                (NodeErrorType.SelfAttentionK, 1),
                (NodeErrorType.SelfAttentionV, 2),
                (NodeErrorType.SelfAttentionO, 3),
            };

            foreach (var (type, call) in expected) {
                gradients.Should().ContainKey(type);
                var analytic = gradients[type];
                // Sample positions derived from each matrix's own shape - Q/K/V are (inputSize x
                // attentionSize) while Wo is (attentionSize x outputSize), so they differ.
                foreach (var (row, col) in new[] { (0u, 0u), (analytic.RowCount / 2, analytic.ColumnCount - 1), (analytic.RowCount - 1, 1u) }) {
                    var numeric = NumericWeightGradient(
                        (c, r, co, delta) => CreateSelf(inputSize, attentionSize, (c, r, co, delta)),
                        input, call, row, col);
                    analytic[row, col].Should().BeApproximately(numeric, 5e-2f,
                        $"dLoss/dW[{row},{col}] for {type}: analytic vs central-difference numeric");
                }
            }
        }

        [Fact]
        public void SingleHeadEquivalenceWithSelfAttention()
        {
            // A multi-head node with one head, non-causal, and identical weights must produce the same
            // output as the single-head SelfAttention node - validating head splitting/concatenation
            // against the independently maintained single-head implementation.
            const uint seq = 4, dModel = 8;
            var input = CreateInput(_cpu, seq, dModel);

            // Both nodes consume weights in the order Wq, Wk, Wv, Wo through the same deterministic
            // pattern, so the single-head multi-head node and SelfAttention share identical matrices.
            var mha = Forward(CreateMultiHead(dModel, 1, false), input);
            var sa = Forward(CreateSelf(dModel, dModel), input);

            mha.RowCount.Should().Be(sa.RowCount);
            mha.ColumnCount.Should().Be(sa.ColumnCount);
            for (uint i = 0; i < seq; i++)
                for (uint j = 0; j < dModel; j++)
                    mha[i, j].Should().BeApproximately(sa[i, j], 1e-4f,
                        $"single-head MultiHeadSelfAttention must match SelfAttention at [{i},{j}]");
        }

        [Fact]
        public void SerialisationRoundTripPreservesWeightsAndCausality()
        {
            const uint seq = 4, dModel = 8, numHeads = 2;
            var input = CreateInput(_cpu, seq, dModel);

            var node = CreateMultiHead(dModel, numHeads, false);
            var before = Forward(node, input);

            var model = node.SerialiseTo(null, null, null);
            model.Description.Should().Be("MHSA");

            var restored = (MultiHeadSelfAttention)_factory.Create(model);
            restored.DModel.Should().Be(dModel);
            restored.NumHeads.Should().Be(numHeads);
            restored.HeadDim.Should().Be(dModel / numHeads);
            restored.IsCausal.Should().BeFalse("the causal flag must survive serialisation");

            var after = Forward(restored, input);
            for (uint i = 0; i < seq; i++)
                for (uint j = 0; j < dModel; j++)
                    after[i, j].Should().BeApproximately(before[i, j], 1e-6f,
                        $"restored node output must match the original at [{i},{j}]");
        }

        [Fact]
        public void InvalidHeadConfigurationThrows()
        {
            var act = () => CreateMultiHead(8, 3); // 8 % 3 != 0
            act.Should().Throw<ArgumentException>();

            var actZero = () => CreateMultiHead(8, 0);
            actZero.Should().Throw<ArgumentOutOfRangeException>();
        }
    }
}