using System;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Validates the <see cref="DropoutHarness"/> statistical helper. At p = 0.5 the current 1/p scale
    /// coincides with the correct 1/(1-p) scale, so the mean output should already equal the constant
    /// input. The full unbiased sweep over p in {0.2, 0.5, 0.8} is asserted together with the B4 fix.
    /// </summary>
    public class DropoutHarnessTests : CpuBase
    {
        [Fact]
        public void DropOutMeanMatchesInputAtHalfDropout()
        {
            var factory = new GraphFactory(_cpu);
            const float p = 0.5f;
            const uint size = 128;
            const int runs = 500;

            var input = _cpu.CreateMatrix(size, size, (_, _) => 1f);
            var mean = DropoutHarness.MeanOutput(_cpu, () => factory.CreateDropOut(p), input, runs);

            // the average of the mean matrix should converge to the input value (1.0)
            float sum = 0f;
            float maxDiff = 0f;
            for (uint i = 0; i < size; i++)
                for (uint j = 0; j < size; j++)
                {
                    sum += mean[i, j];
                    maxDiff = Math.Max(maxDiff, Math.Abs(mean[i, j] - 1f));
                }
            var average = sum / (size * size);

            average.Should().BeApproximately(1f, 0.02f, $"mean output {average:G5} should equal the input");
            maxDiff.Should().BeInRange(0f, 0.3f, $"individual elements deviate from the input by up to {maxDiff:G4}");
        }
    }
}