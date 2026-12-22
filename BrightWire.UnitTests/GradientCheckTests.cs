using System;
using System.Linq;
using BrightData;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Demonstrates the <see cref="GradientCheck"/> helper against nodes whose analytic gradients are
    /// known to be correct (so the check itself is validated). The buggy <c>SquareRootOfInput</c> node is
    /// deliberately not exercised here - its numeric-vs-analytic check is added alongside the B1 fix.
    /// </summary>
    public class GradientCheckTests : CpuBase
    {
        readonly GraphFactory _factory;

        public GradientCheckTests() => _factory = new GraphFactory(_cpu);

        [Fact]
        public void InputSquaredGradientMatchesNumerical()
        {
            var input = _cpu.CreateMatrix(3, 3, (i, j) => (float)((i + 1) * (j + 1)));
            GradientCheck.AssertMatchesNumerical(_cpu, () => _factory.GraphOperation.InputSquared(), input);
        }

        [Fact]
        public void OneMinusGradientMatchesNumerical()
        {
            var input = _cpu.CreateMatrix(3, 3, (i, j) => (float)((i + 1) * (j + 1)));
            GradientCheck.AssertMatchesNumerical(_cpu, () => _factory.GraphOperation.OneMinusInput(), input);
        }

        [Fact]
        public void SigmoidGradientMatchesNumerical()
        {
            var input = _cpu.CreateMatrix(3, 3, (i, j) => (float)((i + 1) * (j + 1)) / 3f);
            GradientCheck.AssertMatchesNumerical(_cpu, () => _factory.SigmoidActivation(), input);
        }

        [Fact]
        public void SquareRootOfGradientMatchesNumerical()
        {
            // B1: the corrected derivative (0.5/sqrt(x)) must now agree with the numerical gradient.
            // Use strictly positive inputs to stay away from the x==0 singularity.
            var input = _cpu.CreateMatrix(3, 3, (i, j) => (float)((i + 1) * (j + 1)));
            GradientCheck.AssertMatchesNumerical(_cpu, () => _factory.GraphOperation.SquareRootOf(), input);
        }

        [Fact]
        public void SquareRootOfZeroInputProducesFiniteGradient()
        {
            // B1: at x==0 the derivative 0.5/sqrt(x) is unbounded, so it must be kept finite. The
            // forward Sqrt adds Math<float>.AlmostZero (so sqrt(0) != exactly 0) and the backprop
            // additionally clamps any exact-zero output to the subgradient 0 - together these guarantee
            // the gradient never becomes NaN/Infinity at the singularity.
            var input = _cpu.CreateMatrix(2, 2, (i, j) => (i == 0 && j == 0) ? 0f : (float)((i + 1) * (j + 1)));
            var context = new TestingContext(_cpu);
            var node = _factory.GraphOperation.SquareRootOf();
            node.Forward(input.AsGraphData(), context);
            var (history, backProp) = context.Forward[0];
            var ones = _cpu.CreateMatrix(2, 2, (_, _) => 1f);
            var grad = backProp.Backward(ones.AsGraphData(), context, [node]).First().Signal.GetMatrix();

            // the singular position must be finite (no NaN/Inf)
            float.IsFinite(grad[0, 0]).Should().BeTrue($"the x==0 gradient must be finite, got {grad[0, 0]}");
            // the non-singular positions must match the corrected analytic gradient 0.5/sqrt(x)
            // (input is [[0,2],[2,4]])
            grad[0, 1].Should().BeApproximately(0.5f / (float)Math.Sqrt(2f), 1e-4f);
            grad[1, 0].Should().BeApproximately(0.5f / (float)Math.Sqrt(2f), 1e-4f);
            grad[1, 1].Should().BeApproximately(0.5f / (float)Math.Sqrt(4f), 1e-4f);
        }

        [Fact]
        public void GeluGradientMatchesNumerical()
        {
            // GELU is smooth, so its closed-form derivative is checked end-to-end through the node:
            // the forward pass uses Gelu() and the node's backprop uses GeluDerivative()
            var input = _cpu.CreateMatrix(3, 3, (i, j) => 0.25f * (i + 1) * (j + 1));
            GradientCheck.AssertMatchesNumerical(_cpu, () => _factory.GeluActivation(), input);
        }
    }
}