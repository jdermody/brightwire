using System;
using BrightData;
using BrightData.LinearAlgebra;
using BrightWire.ExecutionGraph.Node;

namespace BrightWire.UnitTests.Helper
{
    /// <summary>
    /// Statistical harness for dropout-style nodes. Runs a node's forward pass many times over the same
    /// (constant) input with a learning context active (so the random masking path is taken) and returns
    /// the element-wise mean of the outputs. For an unbiased inverted-dropout node the mean should converge
    /// to the input itself, which is exactly the property the B4 fix is expected to restore.
    /// </summary>
    internal static class DropoutHarness
    {
        /// <summary>
        /// Runs the node <paramref name="runs"/> times over <paramref name="input"/> and returns the mean
        /// of the produced outputs.
        /// </summary>
        /// <param name="lap">Linear algebra provider</param>
        /// <param name="nodeFactory">Creates a fresh node for each run</param>
        /// <param name="input">Constant input matrix</param>
        /// <param name="runs">Number of forward passes to average over</param>
        public static IMatrix<float> MeanOutput(LinearAlgebraProvider<float> lap, Func<NodeBase> nodeFactory, IMatrix<float> input, int runs)
        {
            var accumulator = lap.CreateMatrix(input.RowCount, input.ColumnCount, (_, _) => 0f);
            for (var r = 0; r < runs; r++)
            {
                var node = nodeFactory();
                var context = new TestingContext(lap); // learning context is active -> random mask path
                node.Forward(input.AsGraphData(), context);
                accumulator.AddInPlace(context.Forward[0].Item1.Data.GetMatrix());
            }
            accumulator.MultiplyInPlace(1f / runs);
            return accumulator;
        }
    }
}