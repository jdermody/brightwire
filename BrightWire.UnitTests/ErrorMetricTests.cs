using AwesomeAssertions;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using System;
using Xunit;

namespace BrightWire.UnitTests
{
    public class ErrorMetricTests : CpuBase
    {
        [Fact]
        public void Quadratic_DelegatesToMeanSquaredErrorCostFunction()
        {
            var lap = _context.LinearAlgebraProvider;
            var factory = new GraphFactory(lap);
            using var output = lap.CreateVector(0.5f, 1.5f);
            using var target = lap.CreateVector(0.5f, 0.5f);

            // 0.5 * mean((target - output)^2) = 0.5 * (0 + 1) / 2 = 0.25 (mean based, not sum)
            factory.ErrorMetric.Quadratic.Compute(output, target).Should().Be(0.25f);

            // the array overload produces the same result through the same cost function
            factory.ErrorMetric.Quadratic.Compute(new[] { 0.5f, 1.5f }, new[] { 0.5f, 0.5f }).Should().Be(0.25f);
        }

        [Fact]
        public void Quadratic_NaNInput_PropagatesNaN()
        {
            // NaNs are deliberately not sanitised so that degenerated networks can be detected
            var factory = new GraphFactory(_context.LinearAlgebraProvider);
            var error = factory.ErrorMetric.Quadratic.Compute(new[] { float.NaN }, new[] { 0.5f });
            float.IsNaN(error).Should().BeTrue();
        }

        [Fact]
        public void CrossEntropy_ExtremeOutputsStayFinite()
        {
            var factory = new GraphFactory(_context.LinearAlgebraProvider);
            // p=0 for y=1: the epsilon nudge keeps the error finite (~18.42) instead of
            // saturating at 1e20 like the old Constrain-based implementation did
            var error = factory.ErrorMetric.CrossEntropy.Compute(new[] { 0f }, new[] { 1f });
            error.Should().BeApproximately(18.42f, 0.05f);
        }

        [Fact]
        public void CrossEntropy_NaNInput_PropagatesNaN()
        {
            var factory = new GraphFactory(_context.LinearAlgebraProvider);
            var error = factory.ErrorMetric.CrossEntropy.Compute(new[] { float.NaN }, new[] { 1f });
            float.IsNaN(error).Should().BeTrue();
        }

        [Fact]
        public void CalculateErrorSignal_MatchesCostFunctionGradient()
        {
            var lap = _context.LinearAlgebraProvider;
            var factory = new GraphFactory(lap);
            using var output = lap.CreateMatrix(1, 2, lap.CreateSegment(0.5f, 1.5f));
            using var target = lap.CreateMatrix(1, 2, lap.CreateSegment(1f, 0f));

            // both differentiable metrics seed backpropagation with the per-element signal
            // target - output, which is identical to the cost function gradients
            foreach (var metric in new IErrorMetric[] { factory.ErrorMetric.Quadratic, factory.ErrorMetric.CrossEntropy }) {
                using var signal = metric.CalculateErrorSignal(output, target);
                ((float?)signal.ReadOnlySegment[0]).Should().BeApproximately(0.5f, 1e-5f);
                ((float?)signal.ReadOnlySegment[1]).Should().BeApproximately(-1.5f, 1e-5f);
            }
        }

        class ShimMetric : IErrorMetric
        {
            public float Compute(IReadOnlyVector<float> output, IReadOnlyVector<float> targetOutput) => 0f;
            public float Compute(float[] output, float[] targetOutput) => 0f;
            public IMatrix<float> CalculateErrorSignal(IMatrix<float> output, IMatrix<float> targetOutput) => targetOutput.Subtract(output);
            public bool DisplayAsPercentage => false;
        }

        [Fact]
        public void ObsoleteCalculateGradient_Shim_DelegatesToErrorSignal()
        {
            var lap = _context.LinearAlgebraProvider;
            using var output = lap.CreateMatrix(1, 2, lap.CreateSegment(0.5f, 1.5f));
            using var target = lap.CreateMatrix(1, 2, lap.CreateSegment(1f, 0f));
            IErrorMetric metric = new ShimMetric();
#pragma warning disable CS0618 // Type or member is obsolete
            using var signal = metric.CalculateGradient(output, target);
#pragma warning restore CS0618
            ((float?)signal.ReadOnlySegment[0]).Should().BeApproximately(0.5f, 1e-5f);
            ((float?)signal.ReadOnlySegment[1]).Should().BeApproximately(-1.5f, 1e-5f);
        }

        [Fact]
        public void MeanAbsoluteError_Metric()
        {
            var lap = _context.LinearAlgebraProvider;
            var factory = new GraphFactory(lap);
            using var output = lap.CreateVector(0f, 0f);
            using var target = lap.CreateVector(1f, -3f);
            // mean(|target - output|) = (1 + 3) / 2 = 2
            factory.ErrorMetric.MeanAbsoluteError.Compute(output, target).Should().Be(2f);

            // the error signal is the sign of (target - output)
            using var outputMatrix = lap.CreateMatrix(1, 2, lap.CreateSegment(0f, 0f));
            using var targetMatrix = lap.CreateMatrix(1, 2, lap.CreateSegment(1f, -3f));
            using var signal = factory.ErrorMetric.MeanAbsoluteError.CalculateErrorSignal(outputMatrix, targetMatrix);
            ((float?)signal.ReadOnlySegment[0]).Should().BeApproximately(1f, 1e-5f);
            ((float?)signal.ReadOnlySegment[1]).Should().BeApproximately(-1f, 1e-5f);
        }

        [Fact]
        public void RootMeanSquaredError_Metric()
        {
            var lap = _context.LinearAlgebraProvider;
            var factory = new GraphFactory(lap);
            using var output = lap.CreateVector(0f, 0f);
            using var target = lap.CreateVector(3f, 4f);
            // sqrt(mean((target - output)^2)) = sqrt((9 + 16) / 2) = sqrt(12.5)
            factory.ErrorMetric.RootMeanSquaredError.Compute(output, target).Should().BeApproximately(MathF.Sqrt(12.5f), 1e-4f);
        }

        [Fact]
        public void CategoricalCrossEntropy_Metric()
        {
            var lap = _context.LinearAlgebraProvider;
            var factory = new GraphFactory(lap);
            var metric = factory.ErrorMetric.CreateCategoricalCrossEntropy(2);
            using var output = lap.CreateVector(0.5f, 0.5f);
            using var target = lap.CreateVector(1f, 0f);
            // -log(0.5) ~ 0.693
            metric.Compute(output, target).Should().BeApproximately(0.6931f, 1e-3f);

            // the error signal is target - output per element
            using var outputMatrix = lap.CreateMatrix(1, 2, lap.CreateSegment(0.5f, 0.5f));
            using var targetMatrix = lap.CreateMatrix(1, 2, lap.CreateSegment(1f, 0f));
            using var signal = metric.CalculateErrorSignal(outputMatrix, targetMatrix);
            ((float?)signal.ReadOnlySegment[0]).Should().BeApproximately(0.5f, 1e-5f);
            ((float?)signal.ReadOnlySegment[1]).Should().BeApproximately(-0.5f, 1e-5f);
        }

        [Fact]
        public void Perplexity_Metric_IsExponentialOfInner()
        {
            var lap = _context.LinearAlgebraProvider;
            var factory = new GraphFactory(lap);
            using var output = lap.CreateVector(0f);
            using var target = lap.CreateVector(1f);
            // the perplexity metric wraps the cross entropy metric: perplexity = exp(cross entropy)
            var crossEntropy = factory.ErrorMetric.CrossEntropy.Compute(output, target);
            var perplexity = factory.ErrorMetric.Perplexity.Compute(output, target);
            perplexity.Should().BeApproximately(MathF.Exp(crossEntropy), 1e-3f);
        }
    }
}