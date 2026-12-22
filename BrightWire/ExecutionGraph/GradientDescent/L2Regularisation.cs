using System;
using System.IO;
using BrightData;

namespace BrightWire.ExecutionGraph.GradientDescent
{
    /// <summary>
    /// L2 regularisation
    /// </summary>
    internal class L2Regularisation(float lambda) : StochasticGradientDescent
    {
        float _lambda = lambda;

        public override void Update(IMatrix<float> source, IMatrix<float> delta, ILearningContext context)
        {
            // clamp at zero - when learningRate * lambda >= 1 the coefficient would go negative
            // and flip the sign of the weights on every step
            var l2 = Math.Max(0f, 1.0f - (context.LearningRate * _lambda));
            StochasticGradientDescent.Update(source, delta, context, l2, context.LearningRate);
        }

        public override void ReadFrom(GraphFactory factory, BinaryReader reader)
        {
            _lambda = reader.ReadSingle();
        }

        public override void WriteTo(BinaryWriter writer)
        {
            writer.Write(_lambda);
        }
    }
}
