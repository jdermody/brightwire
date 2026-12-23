using System;
using BrightData;
using BrightWire.ExecutionGraph.Node;

namespace BrightWire.ExecutionGraph.Activation
{
    /// <summary>
    /// Softmax activation function
    /// https://en.wikipedia.org/wiki/Softmax_function
    /// </summary>
    internal class SoftMax(string? name = null) : NodeBase(name)
    {
        class Backpropagation(SoftMax source, INumericSegment<float>[] rows) : SingleBackpropagationBase<SoftMax>(source)
        {
            protected override IGraphData Backpropagate(IGraphData errorSignal, IGraphContext context)
            {
                var lap = context.GetLinearAlgebraProvider();
                var matrix = errorSignal.GetMatrix();
                var rowList = matrix.SoftmaxDerivativePerRow(rows);
                var ret = lap.CreateMatrixFromRows(rowList);
                rowList.DisposeAll();
                return errorSignal.ReplaceWith(ret);
            }
        }

        public override (NodeBase FromNode, IGraphData Output, Func<IBackpropagate>? BackProp) ForwardSingleStep(IGraphData signal, uint channel, IGraphContext context, NodeBase? source)
        {
            var lap = context.GetLinearAlgebraProvider();
            var input = signal.GetMatrix();
            var rowList = input.SoftmaxPerRow();
            var output = lap.CreateMatrixFromRows(rowList);
            // SoftmaxPerRow returns raw segments with refcount 0 (unowned). Take
            // ownership before registering them in the scope: exactly one of the
            // backprop's DisposeAll or the scope pop will release them to the pool,
            // and the other becomes a no-op. Registering them without AddRef left
            // their pooled arrays never returned (leak) or, worse, disposed by the
            // scope while the backprop closure still read them.
            foreach(var item in rowList) {
                item.AddRef();
                lap.AddToScope(item);
            }
            return (this, signal.ReplaceWith(output), () => new Backpropagation(this, rowList));
        }
    }
}
