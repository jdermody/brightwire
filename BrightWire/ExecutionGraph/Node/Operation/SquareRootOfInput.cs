using System;
using BrightData;

namespace BrightWire.ExecutionGraph.Node.Operation
{
    /// <summary>
    /// Calculates the square root of the input
    /// </summary>
    internal class SquareRootOfInput(string? name = null) : NodeBase(name)
    {
        /// <summary>
        /// Derivative of sqrt(x) is 0.5/sqrt(x)
        /// </summary>
        class Backpropagation(SquareRootOfInput source, IMatrix<float> output) : SingleBackpropagationBase<SquareRootOfInput>(source)
        {
            protected override IGraphData Backpropagate(IGraphData errorSignal, IGraphContext context)
            {
                var es = errorSignal.GetMatrix();
                // d/dx sqrt(x) = 0.5/sqrt(x) = 0.5/output (NOT 0.5*output). Where the output is zero
                // (i.e. x == 0) the derivative is unbounded, so we use the subgradient 0
                var lap = context.GetLinearAlgebraProvider();
                using var grad = lap.CreateMatrix(es.RowCount, es.ColumnCount, (i, j) => output[i, j] == 0f ? 0f : 0.5f / output[i, j]);
                return errorSignal.ReplaceWith(grad.PointwiseMultiply(es));
            }
        }

        public override (NodeBase FromNode, IGraphData Output, Func<IBackpropagate>? BackProp) ForwardSingleStep(IGraphData signal, uint channel, IGraphContext context, NodeBase? source)
        {
            var input = signal.GetMatrix();
            var output = input.Sqrt();
            return (this, signal.ReplaceWith(output), () => new Backpropagation(this, output));
        }
    }
}
