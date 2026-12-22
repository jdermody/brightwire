using System;
using System.Linq;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Helper;
using BrightWire.ExecutionGraph.Node;
using BrightWire.ExecutionGraph.Node.Gate;
using BrightWire.ExecutionGraph.Node.Layer;
using BrightWire.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Tests for the residual (skip) connection node pair: value correctness (out == x + f(x)) and
    /// a numerical gradient check through a tiny ResidualCapture → FeedForward → ResidualAdd chain,
    /// verifying both paths contribute to dL/dx.
    /// </summary>
    public class ResidualTests : CpuBase
    {
        readonly GraphFactory _factory;

        public ResidualTests() => _factory = new GraphFactory(_cpu);

        static IMatrix<float> CreateInput(LinearAlgebraProvider<float> lap, uint rows = 4, uint cols = 8) =>
            lap.CreateMatrix(rows, cols, (i, j) => 0.05f * (i + 1) * (j + 2));

        static float Sum(IMatrix<float> m)
        {
            float s = 0;
            for (uint i = 0; i < m.RowCount; i++)
                for (uint j = 0; j < m.ColumnCount; j++)
                    s += m[i, j];
            return s;
        }

        /// <summary>
        /// Builds a fresh ResidualCapture → FeedForward → ResidualAdd chain wired together and returns
        /// the first (capture) node, the last (add) node, and the FF node (for weight inspection).
        /// </summary>
        (NodeBase First, NodeBase Last, FeedForward FF) BuildChain(uint dModel, string slot = "s1")
        {
            var capture = new ResidualCapture(slot, "cap");
            var weight = _cpu.CreateMatrix(dModel, dModel, (_, j) => 0.1f);
            var ff = new FeedForward(dModel, dModel, _cpu.CreateVector(dModel, _ => 0.1f),
                weight, _factory.CreateWeightUpdater(weight), "ff");
            var add = new ResidualAdd(slot, "add");

            // wire: capture → ff → add
            capture.Output.Add(new WireToNode(ff));
            ff.Output.Add(new WireToNode(add));

            return (capture, add, ff);
        }

        IMatrix<float> ForwardChain(NodeBase first, IMatrix<float> input, out TestingContext context)
        {
            context = new TestingContext(_cpu);
            first.Forward(input.AsGraphData(), context);
            return context.Forward[^1].Item1.Data.GetMatrix();
        }

        [Fact]
        public void OutputEqualsXPlusFOfX()
        {
            const uint d = 8;
            var input = CreateInput(_cpu, 4, d);
            var (first, _, ff) = BuildChain(d);
            var output = ForwardChain(first, input, out _);

            // f(x) = x * W + b (the FeedForward output without the residual)
            var fOfX = ff.Forward(input);
            var expected = input.Clone();
            expected.AddInPlace(fOfX);

            for (uint i = 0; i < input.RowCount; i++)
                for (uint j = 0; j < d; j++)
                    output[i, j].Should().BeApproximately(expected[i, j], 1e-5f,
                        $"output[{i},{j}] must equal x + f(x)");
        }

        [Fact]
        public void InputGradientMatchesNumerical_ThroughResidual()
        {
            const uint rows = 3, d = 6;
            var input = CreateInput(_cpu, rows, d);
            const float eps = 1e-3f;

            // Analytic: forward, then manually chain the backprops add -> ff -> capture (TestingContext
            // does not walk the ExecutionNode graph, so we recurse by hand). The capture node's output
            // signal is the full dL/dx = dL/dy + W^T * dL/dy.
            var (capture, add, _) = BuildChain(d);
            var ctx = new TestingContext(_cpu);
            capture.Forward(input.AsGraphData(), ctx);
            var ones = _cpu.CreateMatrix(rows, d, (_, _) => 1f);

            var (_, addBack) = ctx.Forward[^1];   // add
            var (_, ffBack) = ctx.Forward[^2];    // ff
            var (_, capBack) = ctx.Forward[^3];   // capture

            var toFf = addBack.Backward(ones.AsGraphData(), ctx, [add]).First().Signal;     // stashes raw
            var toCap = ffBack.Backward(toFf, ctx, [/* ff */]).First().Signal;
            var analytic = capBack.Backward(toCap, ctx, [capture]).First().Signal.GetMatrix();

            // Numerical: central differences of sum(forward(x))
            float maxDiff = 0;
            for (uint i = 0; i < rows; i++) {
                for (uint j = 0; j < d; j++) {
                    var plus = Perturb(input, i, j, +eps);
                    var minus = Perturb(input, i, j, -eps);
                    var (f1, _, _) = BuildChain(d);
                    var (f2, _, _) = BuildChain(d);
                    var lossPlus = Sum(ForwardChain(f1, plus, out _));
                    var lossMinus = Sum(ForwardChain(f2, minus, out _));
                    var numeric = (lossPlus - lossMinus) / (2f * eps);
                    var diff = Math.Abs(analytic[i, j] - numeric);
                    if (diff > maxDiff) maxDiff = diff;
                }
            }

            maxDiff.Should().BeLessThan(1e-2f,
                $"analytic input gradient through the residual chain must match the numerical gradient (max diff {maxDiff:G6})");
        }

        [Fact]
        public void BothPathsContributeToInputGradient()
        {
            // With a zero-weight FF (f(x) = 0), the residual output is just x and dL/dx = ones.
            // With a non-zero FF, dL/dx = ones + W^T. If the capture link were broken (only the
            // f-branch contributed), dL/dx would be just W^T, missing the identity ones.
            const uint rows = 2, d = 4;
            var input = CreateInput(_cpu, rows, d);

            // Zero-weight FF: f(x) = 0, so output = x, dL/dx should be all ones
            var capture = new ResidualCapture("s", "cap");
            var zeroW = _cpu.CreateMatrix(d, d, (_, _) => 0f);
            var ff = new FeedForward(d, d, _cpu.CreateVector(d, _ => 0f), zeroW, _factory.CreateWeightUpdater(zeroW), "ff");
            var add = new ResidualAdd("s", "add");
            capture.Output.Add(new WireToNode(ff));
            ff.Output.Add(new WireToNode(add));

            var ctx = new TestingContext(_cpu);
            capture.Forward(input.AsGraphData(), ctx);
            var ones = _cpu.CreateMatrix(rows, d, (_, _) => 1f);

            // chain add -> ff -> capture by hand
            var (_, addBack) = ctx.Forward[^1];
            var (_, ffBack) = ctx.Forward[^2];
            var (_, capBack) = ctx.Forward[^3];
            var toFf = addBack.Backward(ones.AsGraphData(), ctx, [add]).First().Signal;
            var toCap = ffBack.Backward(toFf, ctx, []).First().Signal;
            var grad = capBack.Backward(toCap, ctx, [capture]).First().Signal.GetMatrix();

            // With f(x) = 0, dL/dy contributes ones via the identity path and W^T*dL/dy = 0 via the
            // f-branch, so the full input gradient is the identity (ones). A broken capture link would
            // drop the identity path and leave only the (zero) f-branch contribution.
            for (uint i = 0; i < rows; i++)
                for (uint j = 0; j < d; j++)
                    grad[i, j].Should().BeApproximately(1f, 1e-6f,
                        $"with zero FF the input gradient must be the identity (ones) at [{i},{j}]");
        }

        IMatrix<float> Perturb(IMatrix<float> input, uint i, uint j, float delta) =>
            _cpu.CreateMatrix(input.RowCount, input.ColumnCount, (a, b) => (a == i && b == j) ? input[a, b] + delta : input[a, b]);
    }
}
