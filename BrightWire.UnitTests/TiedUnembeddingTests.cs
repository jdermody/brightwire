using System;
using System.Linq;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Helper;
using BrightWire.ExecutionGraph.Node;
using BrightWire.ExecutionGraph.Node.Layer;
using BrightWire.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Weight-tied unembedding: the embedding <see cref="FeedForward"/> (vocab -> dModel) and a
    /// <see cref="TiedFeedForward"/> unembedding (dModel -> vocab) share one weight matrix. The
    /// forward must equal input * W^T + bias, and the unembedding's weight gradient must route
    /// into the embedding's weight (both sides of the tie learn from the same parameter).
    /// </summary>
    public class TiedUnembeddingTests : CpuBase
    {
        readonly GraphFactory _factory;
        public TiedUnembeddingTests() => _factory = new GraphFactory(_cpu);

        static IMatrix<float> CreateInput(LinearAlgebraProvider<float> lap, uint rows = 3, uint vocab = 4) =>
            lap.CreateMatrix(rows, vocab, (i, j) => 0.05f * (i + 1) * (j + 2));

        (FeedForward Embed, TiedFeedForward Unembed) Build(uint vocab = 4, uint dModel = 6)
        {
            var init = new DeterministicWeightInit(_cpu);
            var weight = init.CreateWeight(vocab, dModel);
            var bias = init.CreateBias(dModel);
            // Plain SGD updater so the weight move is observable: weight += lr * delta.
            var embed = new FeedForward(vocab, dModel, bias, weight, new BrightWire.ExecutionGraph.GradientDescent.StochasticGradientDescent(), "embed");
            var unembed = new TiedFeedForward(embed, new DeterministicWeightInit(_cpu), "unembed");
            return (embed, unembed);
        }

        [Fact]
        public void ForwardUsesTransposedSharedWeight()
        {
            var (embed, unembed) = Build();
            var input = CreateInput(_cpu);
            var context = new TestingContext(_cpu);
            embed.Forward(input.AsGraphData(), context);
            var hidden = context.Forward[^1].Item1.Data.GetMatrix();

            unembed.Forward(hidden.AsGraphData(), context);
            var output = context.Forward[^1].Item1.Data.GetMatrix();

            output.RowCount.Should().Be(input.RowCount);
            output.ColumnCount.Should().Be(embed.InputSize);
            for (uint i = 0; i < output.RowCount; i++)
                for (uint j = 0; j < output.ColumnCount; j++) {
                    float expected = unembed.BiasForTesting[j];
                    for (uint k = 0; k < embed.OutputSize; k++)
                        expected += hidden[i, k] * embed.Weight[j, k];
                    output[i, j].Should().BeApproximately(expected, 1e-5f,
                        $"tied unembedding must compute hidden * W^T + bias at [{i},{j}]");
                }
        }

        [Fact]
        public void UnembeddingWeightGradientFlowsIntoTheEmbeddingWeight()
        {
            var (embed, unembed) = Build();
            var context = new TestingContext(_cpu);
            ((MockLearningContext)context.LearningContext).LearningRate = 0.1f;
            var hidden = _cpu.CreateMatrix(2, 6, (i, j) => 0.1f * (i + 1) * (j + 2));
            var error = _cpu.CreateMatrix(2, 4, (i, j) => 0.3f * (i + 1) * (j + 1));

            unembed.Forward(hidden.AsGraphData(), context);
            var backProp = context.Forward[^1].Item2;
            // Backward is lazy (an iterator): materialise it or the backprop body never runs.
            backProp.Backward(error.AsGraphData(), context, []).ToList();

            // The tied node's backprop records a Weight error against itself; the mock context
            // captured it. Applying it must route into the embedding's shared weight.
            var captured = ((MockLearningContext)context.LearningContext).Errors
                .Should().ContainSingle(e => e.ErrorType == NodeErrorType.Weight).Subject;
            var before = embed.Weight.Clone();
            unembed.ApplyError(NodeErrorType.Weight, (IMatrix<float>)captured.Error.Clone(), context.LearningContext);
            embed.Weight[0, 0].Should().NotBeApproximately(before[0, 0], 1e-7f,
                "the tied weight gradient must update the shared embedding weight");
        }

        [Fact]
        public void InputGradientMatchesNumerical()
        {
            // The tied unembedding consumes dModel-wide hidden rows (6 columns), not vocab rows.
            var hidden = _cpu.CreateMatrix(3, 6, (i, j) => 0.05f * (i + 1) * (j + 2));
            GradientCheck.AssertMatchesNumerical(_cpu, () => Build().Unembed, hidden);
        }
    }
}
