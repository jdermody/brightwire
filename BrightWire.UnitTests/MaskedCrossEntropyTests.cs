using System;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Masked categorical cross entropy: all-zero target rows contribute no error signal (the
    /// prompt-masking convention), unmasked rows behave exactly like the plain metric.
    /// </summary>
    public class MaskedCrossEntropyTests : CpuBase
    {
        [Fact]
        public void AllZeroTargetRowsProduceZeroErrorSignal()
        {
            var factory = new GraphFactory(_cpu);
            var metric = factory.ErrorMetric.CreateMaskedCategoricalCrossEntropy(3);
            // Row 0: a real one-hot target. Row 1: all-zero (masked prompt row).
            var output = _cpu.CreateMatrix(2, 3, (i, j) => i == 0 ? new[] { 0.6f, 0.3f, 0.1f }[j] : new[] { 0.2f, 0.5f, 0.3f }[j]);
            var target = _cpu.CreateMatrix(2, 3, (i, j) => i == 0 ? (j == 1 ? 1f : 0f) : 0f);

            using var signal = metric.CalculateErrorSignal(output, target);

            for (uint j = 0; j < 3; j++) {
                signal[0, j].Should().BeApproximately(target[0, j] - output[0, j], 1e-6f,
                    $"unmasked row {j} must be target - output");
                signal[1, j].Should().Be(0f, $"masked row {j} must have a zero error signal");
            }
        }

        [Fact]
        public void UnmaskedMetricIsUnaffectedByAllZeroRows()
        {
            var factory = new GraphFactory(_cpu);
            var metric = factory.ErrorMetric.CreateCategoricalCrossEntropy(3);
            var output = _cpu.CreateMatrix(1, 3, (_, j) => new[] { 0.2f, 0.5f, 0.3f }[j]);
            var target = _cpu.CreateMatrix(1, 3, (_, _) => 0f);

            using var signal = metric.CalculateErrorSignal(output, target);

            for (uint j = 0; j < 3; j++)
                signal[0, j].Should().BeApproximately(-output[0, j], 1e-6f,
                    "the plain metric must not treat an all-zero row specially");
        }

        [Fact]
        public void MaskedMetricStillScoresIndividualVectors()
        {
            var factory = new GraphFactory(_cpu);
            var metric = factory.ErrorMetric.CreateMaskedCategoricalCrossEntropy(3);
            var plain = factory.ErrorMetric.CreateCategoricalCrossEntropy(3);

            metric.Compute(new[] { 0.6f, 0.3f, 0.1f }, new[] { 0f, 1f, 0f })
                .Should().BeApproximately(plain.Compute(new[] { 0.6f, 0.3f, 0.1f }, new[] { 0f, 1f, 0f }), 1e-6f,
                    "scalar Compute has no row context and must match the plain metric");
        }
    }
}
