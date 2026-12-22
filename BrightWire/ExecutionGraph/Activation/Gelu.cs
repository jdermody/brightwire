using System;
using BrightData;
using BrightWire.ExecutionGraph.Node;

namespace BrightWire.ExecutionGraph.Activation
{
    /// <summary>
    /// GELU (Gaussian Error Linear Unit) activation
    /// https://arxiv.org/abs/1606.08415
    /// </summary>
    internal class Gelu(string? name = null) : NodeBase(name)
    {
        class Backpropagation(Gelu source, IMatrix<float> matrix) : SingleBackpropagationBase<Gelu>(source)
        {
            protected override IGraphData Backpropagate(IGraphData errorSignal, IGraphContext context)
            {
                using var od = matrix.GeluDerivative();
                var delta = errorSignal.GetMatrix().PointwiseMultiply(od);
                return errorSignal.ReplaceWith(delta);
            }
        }

        public override (NodeBase FromNode, IGraphData Output, Func<IBackpropagate>? BackProp) ForwardSingleStep(IGraphData signal, uint channel, IGraphContext context, NodeBase? source)
        {
            var input = signal.GetMatrix();
            var output = signal.ReplaceWith(input.Gelu());
            return (this, output, () => new Backpropagation(this, input));
        }
    }
}