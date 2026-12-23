using System;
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
    /// Parameter-free sinusoidal positional embedding: value correctness against the closed-form
    /// formula, identity input gradient, stacked-sample tiling, and a serialisation round-trip.
    /// </summary>
    public class SinusoidalPositionalEmbeddingTests : CpuBase
    {
        readonly GraphFactory _factory;
        public SinusoidalPositionalEmbeddingTests() => _factory = new GraphFactory(_cpu);

        static IMatrix<float> CreateInput(LinearAlgebraProvider<float> lap, uint rows = 4, uint dModel = 8) =>
            lap.CreateMatrix(rows, dModel, (i, j) => 0.05f * (i + 1) * (j + 2));

        IMatrix<float> Forward(NodeBase node, IMatrix<float> input)
        {
            var context = new TestingContext(_cpu);
            node.Forward(input.AsGraphData(), context);
            return context.Forward[0].Item1.Data.GetMatrix();
        }

        [Fact]
        public void OutputEqualsInputPlusSinusoidalRow()
        {
            const uint rows = 5, dModel = 8;
            var input = CreateInput(_cpu, rows, dModel);
            var output = Forward(new SinusoidalPositionalEmbedding(rows, dModel, "pos"), input);
            for (uint i = 0; i < rows; i++)
                for (uint j = 0; j < dModel; j++)
                    output[i, j].Should().BeApproximately(input[i, j] + SinusoidalPositionalEmbedding.Value(i, j, dModel), 1e-6f,
                        $"output[{i},{j}] must be input + PE({i},{j})");
        }

        [Fact]
        public void EvenColumnsAreSinOddColumnsAreCos()
        {
            // Position 0: sin(0)=0, cos(0)=1 for every frequency band.
            SinusoidalPositionalEmbedding.Value(0, 0, 8).Should().BeApproximately(0f, 1e-7f);
            SinusoidalPositionalEmbedding.Value(0, 1, 8).Should().BeApproximately(1f, 1e-7f);
            SinusoidalPositionalEmbedding.Value(0, 2, 8).Should().BeApproximately(0f, 1e-7f);
            SinusoidalPositionalEmbedding.Value(0, 3, 8).Should().BeApproximately(1f, 1e-7f);
            // Position 1, column 0: sin(1 / 10000^0) = sin(1).
            SinusoidalPositionalEmbedding.Value(1, 0, 8).Should().BeApproximately(MathF.Sin(1f), 1e-6f);
        }

        [Fact]
        public void StackedSamplesReuseTheSamePositions()
        {
            const uint blockSize = 2, dModel = 4;
            var input = CreateInput(_cpu, 2 * blockSize, dModel);
            var output = Forward(new SinusoidalPositionalEmbedding(blockSize, dModel, "pos"), input);
            for (uint j = 0; j < dModel; j++) {
                // Row blockSize (first row of sample 2) gets PE(0), exactly like row 0.
                output[blockSize, j].Should().BeApproximately(input[blockSize, j] + SinusoidalPositionalEmbedding.Value(0, j, dModel), 1e-6f);
                output[blockSize + 1, j].Should().BeApproximately(input[blockSize + 1, j] + SinusoidalPositionalEmbedding.Value(1, j, dModel), 1e-6f);
            }
        }

        [Fact]
        public void InputGradientIsIdentity()
        {
            GradientCheck.AssertMatchesNumerical(_cpu, () => new SinusoidalPositionalEmbedding(4, 8, "pos"), CreateInput(_cpu, 4, 8));
        }

        [Fact]
        public void SerialisationRoundTripPreservesDimensions()
        {
            var node = new SinusoidalPositionalEmbedding(4, 8, "pos");
            var restored = (SinusoidalPositionalEmbedding)_factory.CreateFrom(node.GetGraph("sin"));
            restored.BlockSize.Should().Be(4);
            restored.DModel.Should().Be(8);

            var input = CreateInput(_cpu, 4, 8);
            var original = Forward(node, input);
            var output = Forward(restored, input);
            for (uint i = 0; i < 4; i++)
                for (uint j = 0; j < 8; j++)
                    output[i, j].Should().BeApproximately(original[i, j], 1e-6f);
        }
    }
}
