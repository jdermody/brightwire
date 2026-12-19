using AwesomeAssertions;
using BrightData;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using System;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Verifies that the cost-function backed error metrics accept CPU backed vectors while running
    /// on the CUDA provider. Execution results keep CPU copies of the output/target rows (see
    /// ExecutionResult, which uses AllRowsAsReadOnly(true)), so the vectors handed to Compute are
    /// never device resident when training runs on the GPU.
    /// </summary>
    [Collection("Cuda")]
    public class ErrorMetricCudaTests : CudaBase
    {
        [Fact]
        public void CostFunctionMetrics_AcceptCpuBackedVectors()
        {
            var factory = new GraphFactory(_cuda);

            // mimic an execution result: matrix rows copied to the host as read only vectors
            using var outputMatrix = _cpu.CreateMatrix(1, 2, _cpu.CreateSegment(0.5f, 1.5f));
            using var targetMatrix = _cpu.CreateMatrix(1, 2, _cpu.CreateSegment(0.5f, 0.5f));
            var outputRows = outputMatrix.AllRowsAsReadOnly(true);
            var targetRows = targetMatrix.AllRowsAsReadOnly(true);

            // half mean squared error: 0.5 * mean((0.5 - 0.5)^2, (0.5 - 1.5)^2) = 0.25
            factory.ErrorMetric.Quadratic.Compute(outputRows[0], targetRows[0]).Should().Be(0.25f);

            // mean absolute error: mean(|0|, |-1|) = 0.5
            factory.ErrorMetric.MeanAbsoluteError.Compute(outputRows[0], targetRows[0]).Should().Be(0.5f);

            // root mean squared error: sqrt(mean(0, 1)) = sqrt(0.5)
            factory.ErrorMetric.RootMeanSquaredError.Compute(outputRows[0], targetRows[0]).Should().BeApproximately(MathF.Sqrt(0.5f), 1e-4f);

            // cross entropy and perplexity stay finite (predictions are clamped and nudged)
            factory.ErrorMetric.CrossEntropy.Compute(outputRows[0], targetRows[0]).Should().BePositive();
            factory.ErrorMetric.Perplexity.Compute(outputRows[0], targetRows[0]).Should().BePositive();

            // categorical cross entropy over 2 classes: -mean(sum(expected * log(clamped predicted)))
            factory.ErrorMetric.CreateCategoricalCrossEntropy(2).Compute(outputRows[0], targetRows[0]).Should().BeApproximately(0.3466f, 1e-3f);
        }

        [Fact]
        public void ScalarEvaluation_OnDeviceBackedVectors_ReadsBackToHost()
        {
            // scalar Compute overloads are host evaluated by design: device backed vectors are
            // read back to the host (single transfer) rather than scored with GPU kernel launches
            var factory = new GraphFactory(_cuda);
            using var outputMatrix = _cuda.CreateMatrix(1, 2, _cuda.CreateSegment(0.5f, 1.5f));
            using var targetMatrix = _cuda.CreateMatrix(1, 2, _cuda.CreateSegment(0.5f, 0.5f));

            // rows that stay on the device (no copy made by AllRowsAsReadOnly)
            var outputRows = outputMatrix.AllRowsAsReadOnly(false);
            var targetRows = targetMatrix.AllRowsAsReadOnly(false);

            // half mean squared error: 0.5 * mean((0.5 - 0.5)^2, (0.5 - 1.5)^2) = 0.25
            factory.ErrorMetric.Quadratic.Compute(outputRows[0], targetRows[0]).Should().Be(0.25f);
            factory.ErrorMetric.CreateCategoricalCrossEntropy(2).Compute(outputRows[0], targetRows[0]).Should().BeApproximately(0.3466f, 1e-3f);
        }
    }
}