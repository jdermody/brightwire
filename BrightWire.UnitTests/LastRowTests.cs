using System;
using System.Linq;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Node.Operation;
using BrightWire.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Tests for the <see cref="LastRow"/> slicing node (many-to-one mode): the forward pass keeps
    /// only the last row of each contiguous block of <c>blockSize</c> rows, and the backpropagation
    /// scatters the error back to exactly those rows (zero gradient everywhere else), verified by a
    /// central-difference gradient check.
    /// </summary>
    public class LastRowTests : CpuBase
    {
        [Fact]
        public void ForwardKeepsOnlyLastRowOfEachBlock()
        {
            const uint blockSize = 3, cols = 4;
            var input = _cpu.CreateMatrix(blockSize * 2, cols, (i, j) => 10f * i + j);
            var node = new LastRow(blockSize, "last");
            var context = new TestingContext(_cpu);
            node.Forward(input.AsGraphData(), context);
            var output = context.Forward[0].Item1.Data.GetMatrix();

            output.RowCount.Should().Be(2);
            output.ColumnCount.Should().Be(cols);
            for (uint j = 0; j < cols; j++)
            {
                output[0, j].Should().BeApproximately(20f + j, 1e-6f, "first sample keeps its last row (row 2)");
                output[1, j].Should().BeApproximately(50f + j, 1e-6f, "second sample keeps its last row (row 5)");
            }
        }

        [Fact]
        public void InputGradientMatchesNumerical()
        {
            // The loss is the sum of the (reduced) outputs, so the analytic gradient must be 1 on
            // last rows and 0 on dropped rows - the central difference must agree element-wise.
            var input = _cpu.CreateMatrix(6, 3, (i, j) => 0.1f * (i + 1) * (j + 2) + 0.03f * j * j * (i + 1));
            GradientCheck.AssertMatchesNumerical(_cpu, () => new LastRow(3, "last"), input);
        }

        [Fact]
        public void BackpropagatesZeroGradientToDroppedRows()
        {
            const uint blockSize = 2, cols = 3;
            var input = _cpu.CreateMatrix(blockSize * 2, cols, (i, j) => 0.2f * i + 0.1f * j);
            var node = new LastRow(blockSize, "last");
            var context = new TestingContext(_cpu);
            node.Forward(input.AsGraphData(), context);
            var (_, backProp) = context.Forward[0];
            var ones = _cpu.CreateMatrix(2, cols, (_, _) => 1f);
            var grad = backProp.Backward(ones.AsGraphData(), context, [node]).First().Signal.GetMatrix();

            for (uint i = 0; i < grad.RowCount; i++)
                for (uint j = 0; j < cols; j++)
                {
                    var isLast = (i + 1) % blockSize == 0;
                    grad[i, j].Should().BeApproximately(isLast ? 1f : 0f, 1e-6f,
                        $"row {i} is {(isLast ? "a last row (gradient passes through)" : "dropped (gradient must be zero)")}");
                }
        }

        [Fact]
        public void RejectsRowCountNotMultipleOfBlockSize()
        {
            var node = new LastRow(3, "last");
            var context = new TestingContext(_cpu);
            var input = _cpu.CreateMatrix(4, 2, (i, j) => i + j);
            Action act = () => node.Forward(input.AsGraphData(), context);
            act.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void SerialisationRoundTripPreservesBlockSize()
        {
            var factory = new GraphFactory(_cpu);
            var node = new LastRow(5, "last");
            var model = node.GetGraph("last");
            model.Should().NotBeNull();
            var restored = factory.CreateFrom(model);
            restored.Should().BeOfType<LastRow>();
            var input = _cpu.CreateMatrix(5, 2, (i, j) => 10f * i + j);
            var context = new TestingContext(_cpu);
            restored.Forward(input.AsGraphData(), context);
            var output = context.Forward[0].Item1.Data.GetMatrix();
            output.RowCount.Should().Be(1);
            output[0, 0].Should().BeApproximately(40f, 1e-6f);
            output[0, 1].Should().BeApproximately(41f, 1e-6f);
        }
    }
}
