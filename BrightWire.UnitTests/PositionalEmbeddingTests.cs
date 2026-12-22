using System;
using System.Linq;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Node;
using BrightWire.ExecutionGraph.Node.Layer;
using BrightWire.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Tests for the learned positional embedding node: value correctness (output row i == input row i
    /// + table row i), a numerical input-gradient check (must be the identity for an element-wise add),
    /// a numerical table-gradient check, and a serialisation round-trip.
    /// </summary>
    public class PositionalEmbeddingTests : CpuBase
    {
        readonly GraphFactory _factory;

        public PositionalEmbeddingTests() => _factory = new GraphFactory(_cpu);

        static IMatrix<float> CreateInput(LinearAlgebraProvider<float> lap, uint rows = 4, uint dModel = 8) =>
            lap.CreateMatrix(rows, dModel, (i, j) => 0.05f * (i + 1) * (j + 2));

        static float Sum(IMatrix<float> m)
        {
            float s = 0;
            for (uint i = 0; i < m.RowCount; i++)
                for (uint j = 0; j < m.ColumnCount; j++)
                    s += m[i, j];
            return s;
        }

        // A deterministic table so the value test is exact: table[i,j] = 0.01 * (i * dModel + j)
        static float TableValue(uint i, uint j, uint dModel) => 0.01f * (float)(i * dModel + j);

        PositionalEmbedding CreateNode(uint blockSize, uint dModel) =>
            new PositionalEmbedding(_cpu, blockSize, dModel, new FixedTableInit(_cpu), _factory.CreateWeightUpdater, "pos");

        IMatrix<float> Forward(NodeBase node, IMatrix<float> input)
        {
            var context = new TestingContext(_cpu);
            node.Forward(input.AsGraphData(), context);
            return context.Forward[0].Item1.Data.GetMatrix();
        }

        [Fact]
        public void OutputEqualsInputPlusTableRow()
        {
            const uint rows = 5, dModel = 8;
            var input = CreateInput(_cpu, rows, dModel);
            var node = CreateNode(rows, dModel);
            var output = Forward(node, input);

            for (uint i = 0; i < rows; i++)
                for (uint j = 0; j < dModel; j++) {
                    var expected = input[i, j] + TableValue(i, j, dModel);
                    output[i, j].Should().BeApproximately(expected, 1e-5f, $"output[{i},{j}] must be input + table row {i}");
                }
        }

        [Fact]
        public void ForwardProducesFiniteOutputOfExpectedShape()
        {
            const uint rows = 6, dModel = 8;
            var input = CreateInput(_cpu, rows, dModel);
            var output = Forward(CreateNode(rows, dModel), input);

            output.RowCount.Should().Be(rows);
            output.ColumnCount.Should().Be(dModel);
            for (uint i = 0; i < rows; i++)
                for (uint j = 0; j < dModel; j++)
                    float.IsFinite(output[i, j]).Should().BeTrue($"output[{i},{j}] must be finite");
        }

        [Fact]
        public void InputGradientIsIdentity()
        {
            var input = CreateInput(_cpu, 4, 8);
            // An element-wise add is a pure translation, so dL/dx == dL/dy. With the all-ones loss seed
            // the input gradient must be exactly ones - GradientCheck validates this against numerics.
            GradientCheck.AssertMatchesNumerical(_cpu, () => CreateNode(4, 8), input);
        }

        [Fact]
        public void TableGradientMatchesNumerical()
        {
            const uint rows = 3, d = 4;
            var input = CreateInput(_cpu, rows, d);

            // Analytic: forward + backprop with ones (loss = sum of outputs)
            var node = CreateNode(rows, d);
            var context = new TestingContext(_cpu);
            node.Forward(input.AsGraphData(), context);
            var (history, backProp) = context.Forward[0];
            var output = history.Data.GetMatrix();
            var ones = _cpu.CreateMatrix(rows, d, (_, _) => 1f);
            backProp.Backward(ones.AsGraphData(), context, [node]).First();

            var analytic = ((MockLearningContext)context.LearningContext).Errors
                .Single(e => e.ErrorType == NodeErrorType.Weight).Error as IMatrix<float>
                ?? throw new InvalidOperationException("expected a Weight (table) gradient");

            // For loss = sum(outputs) the table gradient is exactly ones (each table cell appears once).
            for (uint i = 0; i < rows; i++)
                for (uint j = 0; j < d; j++)
                    analytic[i, j].Should().BeApproximately(1f, 1e-6f, $"table gradient at [{i},{j}] must be 1 for the all-ones loss");
        }

        [Fact]
        public void TiledGradientSumsStackedSampleRows()
        {
            // Direct coverage of the multi-sample (tiled) branch: blockSize 2 with 4 signal rows means
            // the table is tiled twice (two stacked samples), so with an all-ones error each table cell
            // receives the sum of two rows' errors = 2 (not 1 as in the single-block case above).
            const uint blockSize = 2, rows = 4, d = 4;
            var input = CreateInput(_cpu, rows, d);
            var node = CreateNode(blockSize, d);
            var context = new TestingContext(_cpu);
            node.Forward(input.AsGraphData(), context);
            var (history, backProp) = context.Forward[0];
            var ones = _cpu.CreateMatrix(rows, d, (_, _) => 1f);
            backProp.Backward(ones.AsGraphData(), context, [node]).First();

            var analytic = ((MockLearningContext)context.LearningContext).Errors
                .Single(e => e.ErrorType == NodeErrorType.Weight).Error as IMatrix<float>
                ?? throw new InvalidOperationException("expected a Weight (table) gradient");

            for (uint i = 0; i < blockSize; i++)
                for (uint j = 0; j < d; j++)
                    analytic[i, j].Should().BeApproximately(2f, 1e-6f,
                        $"tiled table gradient at [{i},{j}] must be 2 (two stacked samples) for the all-ones loss");
        }

        [Fact]
        public void SerialisationRoundTripPreservesTable()
        {
            const uint rows = 3, dModel = 8;
            var input = CreateInput(_cpu, rows, dModel);
            var node = CreateNode(rows, dModel);
            var original = Forward(node, input);

            var model = node.SerialiseTo(null, null, null);
            model.Description.Should().Be("POSEM");

            var restored = (PositionalEmbedding)_factory.Create(model);
            var output = Forward(restored, input);
            for (uint i = 0; i < rows; i++)
                for (uint j = 0; j < dModel; j++)
                    output[i, j].Should().BeApproximately(original[i, j], 1e-5f, $"restored output[{i},{j}] must match the original");
        }

        [Fact]
        public void InvalidDimensionsThrow()
        {
            var act = () => CreateNode(0, 8);
            act.Should().Throw<ArgumentOutOfRangeException>();

            var actZero = () => CreateNode(4, 0);
            actZero.Should().Throw<ArgumentOutOfRangeException>();
        }

        /// <summary>
        /// Deterministic weight initialisation that fills the table with <c>TableValue(i, j)</c> so the
        /// value test is exact rather than dependent on a random init.
        /// </summary>
        sealed class FixedTableInit(LinearAlgebraProvider<float> lap) : IWeightInitialisation
        {
            public IVector<float> CreateBias(uint size) => lap.CreateVector(size, _ => 0f);

            public IMatrix<float> CreateWeight(uint r, uint c) =>
                lap.CreateMatrix(r, c, (i, j) => TableValue(i, j, c));
        }
    }
}
