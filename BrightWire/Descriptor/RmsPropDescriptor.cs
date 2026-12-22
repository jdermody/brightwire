using System;
using BrightData;
using BrightWire.ExecutionGraph.GradientDescent;

namespace BrightWire.Descriptor
{
    /// <summary>
    /// Creates a rms prop gradient descent optimiser
    /// </summary>
    internal sealed class RmsPropDescriptor : ICreateTemplateBasedGradientDescent
    {
        readonly float _decay;

        public RmsPropDescriptor(float decay = 0.9f)
        {
            if (decay < 0 || decay >= 1 || float.IsNaN(decay))
                throw new ArgumentOutOfRangeException(nameof(decay), decay, "Decay must be in the range [0, 1)");
            _decay = decay;
        }

        public IGradientDescentOptimisation Create(IGradientDescentOptimisation prev, IMatrix<float> template, IPropertySet propertySet)
        {
            var cache = propertySet.LinearAlgebraProvider.CreateMatrix(template.RowCount, template.ColumnCount, true);
            return new RmsProp(_decay, cache, prev);
        }
    }
}
