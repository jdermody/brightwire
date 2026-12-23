using System;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Node;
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
    [Theory]
    [InlineData(0.2f)]
    [InlineData(0.5f)]
    [InlineData(0.8f)]
    public void DropOutMeanMatchesInput(float p)
    {
        var factory = new GraphFactory(_cpu);
        const uint size = 128;
        const int runs = 500;

        var input = _cpu.CreateMatrix(size, size, (_, _) => 1f);
        var mean = DropoutHarness.MeanOutput(_cpu, () => factory.CreateDropOut(p), input, runs);

        float sum = 0f;
        for (uint i = 0; i < size; i++)
            for (uint j = 0; j < size; j++)
                sum += mean[i, j];
        var average = sum / (size * size);

        average.Should().BeApproximately(1f, 0.02f, $"mean output {average:G5} should equal the input at p={p}");
    }

    [Theory]
    [InlineData(0.2f)]
    [InlineData(0.8f)]
    public void DropConnectMeanMatchesUnmaskedOutput(float p)
    {
        var factory = new GraphFactory(_cpu);
        const uint size = 128;
        const int runs = 200;

        var input = _cpu.CreateMatrix(size, size, (_, _) => 1f);
        NodeBase CreateNode()
        {
            // ones weights + zero bias: unmasked output is `size` in every cell
            var weight = _cpu.CreateMatrix(size, size, (_, _) => 1f);
            var bias = _cpu.CreateVector(size, _ => 0f);
            return new BrightWire.ExecutionGraph.Node.Filter.DropConnect(_context, p, size, size, bias, weight, factory.CreateWeightUpdater(weight));
        }
        var mean = DropoutHarness.MeanOutput(_cpu, CreateNode, input, runs);

        float sum = 0f;
        for (uint i = 0; i < size; i++)
            for (uint j = 0; j < size; j++)
                sum += mean[i, j];
        var average = sum / (size * size);

        average.Should().BeApproximately(size, size * 0.02f, $"mean output {average:G5} should equal the unmasked output at p={p}");
    }
}
}


