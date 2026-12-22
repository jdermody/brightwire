using System;
using BrightData;
using BrightWire.ExecutionGraph.GradientDescent;

namespace BrightWire.Descriptor
{
    /// <summary>
    /// Creates a momentum gradient descent optimiser
    /// </summary>
    internal sealed class MomentumDescriptor : ICreateTemplateBasedGradientDescent
    {
        readonly float _momentum;

        public MomentumDescriptor(float momentum = 0.9f)
        {
            if (momentum < 0 || momentum >= 1 || float.IsNaN(momentum))
                throw new ArgumentOutOfRangeException(nameof(momentum), momentum, "Momentum must be in the range [0, 1)");
            _momentum = momentum;
        }

        public IGradientDescentOptimisation Create(IGradientDescentOptimisation prev, IMatrix<float> template, IPropertySet propertySet)
        {
            var cache = propertySet.LinearAlgebraProvider.CreateMatrix(template.RowCount, template.ColumnCount, true);
            return new Momentum(_momentum, cache, prev);
        }
    }
}
