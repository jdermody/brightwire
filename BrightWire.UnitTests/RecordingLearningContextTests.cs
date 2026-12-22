using System;
using System.Linq;
using BrightData;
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
    /// Validates the <see cref="RecordingLearningContext"/> helper: that errors are captured, that the
    /// captured tensor is an independent copy (survives disposal of the original), and that the lookup
    /// helpers filter by node and type correctly.
    /// </summary>
    public class RecordingLearningContextTests : CpuBase
    {
        readonly GraphFactory _factory;

        public RecordingLearningContextTests() => _factory = new GraphFactory(_cpu);

        [Fact]
        public void RecordsAnIndependentCopyOfTheTensor()
        {
            var context = new RecordingLearningContext { LearningRate = 0.1f };
            var node = _factory.GraphOperation.InputSquared();
            var tensor = _cpu.CreateMatrix(2, 2, (i, j) => (float)(i + j + 1));

            context.AddError(NodeErrorType.Bias, node, tensor);

            // disposing the original must not affect the recorded copy
            tensor.Dispose();
            var recorded = context.Errors.Single();
            recorded.Type.Should().Be(NodeErrorType.Bias);
            recorded.Node.Should().BeSameAs(node);
            var matrix = (IMatrix<float>)recorded.Error;
            for (uint i = 0; i < 2; i++)
                for (uint j = 0; j < 2; j++)
                    matrix[i, j].Should().Be((float)(i + j + 1));
        }

        [Fact]
        public void FiltersAndRetrievesErrorsByNodeAndType()
        {
            var context = new RecordingLearningContext();
            var a = _factory.GraphOperation.InputSquared();
            var b = _factory.GraphOperation.OneMinusInput();

            context.AddError(NodeErrorType.Bias, a, _cpu.CreateMatrix(1, 1, (_, _) => 1f));
            context.AddError(NodeErrorType.Weight, a, _cpu.CreateMatrix(1, 1, (_, _) => 2f));
            context.AddError(NodeErrorType.Bias, b, _cpu.CreateMatrix(1, 1, (_, _) => 3f));

            context.ErrorsFor(a, NodeErrorType.Bias).Should().HaveCount(1);
            ((IMatrix<float>)context.LastError(a, NodeErrorType.Weight)!)[0, 0].Should().Be(2f);
            ((IMatrix<float>)context.LastError(b, NodeErrorType.Bias)!)[0, 0].Should().Be(3f);
            context.LastError(a, NodeErrorType.Default).Should().BeNull();
        }

        [Fact]
        public void ApplyUpdatesIsANoOpButIsRecorded()
        {
            var context = new RecordingLearningContext();
            context.ApplyUpdates();
            context.ApplyUpdates();
            context.ApplyUpdatesCount.Should().Be(2);
        }

        [Fact]
        public void TiedFeedForwardBiasIsAveragedOverBatch()
        {
            // B2: the tied bias gradient must be averaged over the batch (row count), matching
            // FeedForward.UpdateBias, not over the output (column) count.
            var layer = (IFeedForward)_factory.CreateFeedForward(3, 3);
            var tied = (TiedFeedForward)_factory.CreateTiedFeedForward(layer);
            var context = new RecordingLearningContext { LearningRate = 0.5f };

            const uint Rows = 4, Cols = 3;
            var before = new float[Cols];
            for (uint j = 0; j < Cols; j++)
                before[j] = tied.BiasForTesting[j];

            // every element of the delta is 1.0, so each column sum == Rows
            var delta = _cpu.CreateMatrix(Rows, Cols, (_, _) => 1.0f);
            tied.UpdateBias(delta, context);

            for (uint j = 0; j < Cols; j++) {
                var after = tied.BiasForTesting[j];
                var expectedDelta = (Rows / (float)Rows) * context.LearningRate; // == LearningRate
                (after - before[j]).Should().BeApproximately(expectedDelta, 1e-5f,
                    $"bias[{j}] should increase by columnSum/RowCount*lr = {expectedDelta}, not the old column-count normalisation");
            }
        }
    }
}