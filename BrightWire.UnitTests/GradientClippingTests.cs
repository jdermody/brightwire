using System;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Engine.Helper;
using BrightWire.ExecutionGraph.Node.Layer;
using BrightWire.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Global-norm gradient clipping and coupled L2 weight decay in
    /// <see cref="LearningContext.ApplyUpdates"/>. Observed through plain SGD (weight += lr·delta),
    /// so the applied delta is recoverable from the weight change: W_after − W_before = lr·delta.
    /// </summary>
    public class GradientClippingTests : CpuBase
    {
        LearningContext CreateContext(GraphFactory factory)
            => new(factory, factory.ErrorMetric.CreateCategoricalCrossEntropy(2));

        FeedForward CreateFeedForward(GraphFactory factory)
        {
            var init = new DeterministicWeightInit(_cpu);
            var weight = init.CreateWeight(2, 2);
            var bias = init.CreateBias(2);
            return new FeedForward(2, 2, bias, weight, new BrightWire.ExecutionGraph.GradientDescent.StochasticGradientDescent(), "ff");
        }

        [Fact]
        public void LargeGradientsAreRescaledToTheClipNorm()
        {
            var factory = new GraphFactory(_cpu);
            var context = CreateContext(factory);
            context.GradientClipNorm = 1f;
            context.LearningRate = 1f;
            var ff = CreateFeedForward(factory);
            var before = ff.Weight.Clone();
            // Entries 3,4,0,0 => Frobenius norm 5; clipped by factor 1/5 => 0.6, 0.8.
            context.AddError(NodeErrorType.Weight, ff, _cpu.CreateMatrix(2, 2, (i, j) => (i, j) switch { (0, 0) => 3f, (0, 1) => 4f, _ => 0f }));
            context.ApplyUpdates();

            ff.Weight[0, 0].Should().BeApproximately(before[0, 0] + 0.6f, 1e-6f, "first entry rescaled by 1/5");
            ff.Weight[0, 1].Should().BeApproximately(before[0, 1] + 0.8f, 1e-6f, "second entry rescaled by 1/5");
            ff.Weight[1, 0].Should().BeApproximately(before[1, 0], 1e-6f);
            ff.Weight[1, 1].Should().BeApproximately(before[1, 1], 1e-6f);
        }

        [Fact]
        public void ClippingLeavesSmallGradientsAlone()
        {
            var factory = new GraphFactory(_cpu);
            var context = CreateContext(factory);
            context.GradientClipNorm = 10f;
            context.LearningRate = 1f;
            var ff = CreateFeedForward(factory);
            var before = ff.Weight.Clone();
            // Norm 0.5 < 10 => no rescale.
            context.AddError(NodeErrorType.Weight, ff, _cpu.CreateMatrix(2, 2, (i, j) => (i, j) switch { (0, 0) => 0.3f, (0, 1) => 0.4f, _ => 0f }));
            context.ApplyUpdates();

            ff.Weight[0, 0].Should().BeApproximately(before[0, 0] + 0.3f, 1e-6f);
            ff.Weight[0, 1].Should().BeApproximately(before[0, 1] + 0.4f, 1e-6f);
        }

        [Fact]
        public void WeightDecayShrinksWeights()
        {
            var factory = new GraphFactory(_cpu);
            var context = CreateContext(factory);
            context.WeightDecay = 0.1f;
            context.LearningRate = 1f;
            var ff = CreateFeedForward(factory);
            var before = ff.Weight.Clone();
            // Zero gradient: the decay term must shrink the weight. The engine's error signal
            // is target - output and updates ADD it, so coupled L2 subtracts λ·W from the signal
            // (a "+" here would inflate the weights by (1 + λ) per update and diverge).
            context.AddError(NodeErrorType.Weight, ff, _cpu.CreateMatrix(2, 2, (_, _) => 0f));
            context.ApplyUpdates();

            for (uint i = 0; i < 2; i++)
                for (uint j = 0; j < 2; j++)
                    ff.Weight[i, j].Should().BeApproximately(before[i, j] * 0.9f, 1e-6f,
                        $"entry [{i},{j}] shrinks by λ·W with λ=0.1");
        }
    }
}
