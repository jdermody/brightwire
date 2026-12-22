using System;
using System.Linq;
using BrightData;
using BrightData.LinearAlgebra;
using BrightWire.ExecutionGraph.Node;
using AwesomeAssertions;

namespace BrightWire.UnitTests.Helper
{
    /// <summary>
    /// Numerical gradient checker. Compares the analytic input-gradient (obtained by running a node's
    /// <c>Backward</c>) against a central-difference numerical gradient of a scalar loss built on the
    /// forward output. By default the loss is the <em>sum</em> of the outputs, so the seed error
    /// signal (dLoss/dOutput) is the all-ones matrix. A fresh node is created for every evaluation so
    /// stateful or random nodes are handled safely. This is the highest-leverage regression guard: it
    /// would have caught the <c>SquareRootOfInput</c> derivative bug and covers all operation/activation nodes.
    /// </summary>
    internal static class GradientCheck
    {
        /// <summary>
        /// Asserts that the analytic gradient of <c>sum(forward(input))</c> with respect to
        /// <paramref name="input"/> matches the central-difference numerical gradient element-wise.
        /// </summary>
        /// <param name="lap">Linear algebra provider</param>
        /// <param name="nodeFactory">Creates a fresh node for each evaluation</param>
        /// <param name="input">Input matrix (use strictly positive values for nodes with singularities)</param>
        /// <param name="eps">Perturbation half-size for the central difference</param>
        /// <param name="tolerance">Allowed maximum absolute difference per element</param>
        public static void AssertMatchesNumerical(
            LinearAlgebraProvider<float> lap,
            Func<NodeBase> nodeFactory,
            IMatrix<float> input,
            float eps = 1e-3f,
            float tolerance = 1e-2f)
        {
            // analytic: forward, then backpropagate dLoss/dOutput = ones (loss = sum of outputs)
            var node = nodeFactory();
            var context = new TestingContext(lap);
            node.Forward(input.AsGraphData(), context);
            var (history, backProp) = context.Forward[0];
            var output = history.Data.GetMatrix();
            var ones = lap.CreateMatrix(output.RowCount, output.ColumnCount, (_, _) => 1f);
            var analytic = backProp.Backward(ones.AsGraphData(), context, [node]).First().Signal.GetMatrix();

            // numerical: central differences of the scalar loss = sum(forward(input))
            var (maxDiff, maxI, maxJ, maxAnalytic, maxNumeric) = (0f, 0u, 0u, 0f, 0f);
            for (uint i = 0; i < input.RowCount; i++)
            {
                for (uint j = 0; j < input.ColumnCount; j++)
                {
                    var plus = Perturb(lap, input, i, j, +eps);
                    var minus = Perturb(lap, input, i, j, -eps);
                    var lossPlus = Loss(Forward(lap, nodeFactory, plus));
                    var lossMinus = Loss(Forward(lap, nodeFactory, minus));
                    var numeric = (lossPlus - lossMinus) / (2f * eps);
                    var diff = Math.Abs(analytic[i, j] - numeric);
                    if (diff > maxDiff)
                        (maxDiff, maxI, maxJ, maxAnalytic, maxNumeric) = (diff, i, j, analytic[i, j], numeric);
                }
            }

            maxDiff.Should().BeInRange(0f, tolerance,
                $"analytic and numerical gradients differ by {maxDiff:G6} at [{maxI},{maxJ}] " +
                $"(analytic={maxAnalytic:G6}, numeric={maxNumeric:G6}) which exceeds the tolerance {tolerance:G6}");
        }

        static IMatrix<float> Perturb(LinearAlgebraProvider<float> lap, IMatrix<float> input, uint i, uint j, float delta)
        {
            var value = input[i, j];
            return lap.CreateMatrix(input.RowCount, input.ColumnCount, (a, b) => (a == i && b == j) ? value + delta : input[a, b]);
        }

        static IMatrix<float> Forward(LinearAlgebraProvider<float> lap, Func<NodeBase> nodeFactory, IMatrix<float> input)
        {
            var node = nodeFactory();
            var context = new TestingContext(lap);
            node.Forward(input.AsGraphData(), context);
            return context.Forward[0].Item1.Data.GetMatrix();
        }

        static float Loss(IMatrix<float> matrix)
        {
            float sum = 0f;
            for (uint i = 0; i < matrix.RowCount; i++)
                for (uint j = 0; j < matrix.ColumnCount; j++)
                    sum += matrix[i, j];
            return sum;
        }
    }
}