using System;
using BrightData;
using BrightWire.ExecutionGraph.GradientDescent;

namespace BrightWire.Descriptor
{
    internal sealed class AdamDescriptor : ICreateTemplateBasedGradientDescent
    {
        readonly float _decay;
        readonly float _decay2;
        readonly bool _useStepCount;

        /// <summary>
        /// Creates an adam gradient descent optimisation
        /// </summary>
        /// <param name="decay">First decay parameter (beta1)</param>
        /// <param name="decay2">Second decay parameter (beta2)</param>
        /// <param name="useStepCount">If true (default), Adam's bias correction uses the per-optimiser update step count; if false, it uses the epoch count (legacy behaviour)</param>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public AdamDescriptor(float decay = 0.9f, float decay2 = 0.99f, bool useStepCount = true)
        {
            if (decay < 0 || decay >= 1 || float.IsNaN(decay))
                throw new ArgumentOutOfRangeException(nameof(decay), decay, "Decay must be in the range [0, 1)");
            if (decay2 < 0 || decay2 >= 1 || float.IsNaN(decay2))
                throw new ArgumentOutOfRangeException(nameof(decay2), decay2, "Decay2 must be in the range [0, 1)");
            _decay = decay;
            _decay2 = decay2;
            _useStepCount = useStepCount;
        }

        public IGradientDescentOptimisation Create(IGradientDescentOptimisation prev, IMatrix<float> template, IPropertySet propertySet)
        {
            var cache = propertySet.LinearAlgebraProvider.CreateMatrix(template.RowCount, template.ColumnCount, true);
            var cache2 = propertySet.LinearAlgebraProvider.CreateMatrix(template.RowCount, template.ColumnCount, true);
            return new Adam(_decay, _decay2, _useStepCount, cache, cache2, prev);
        }
    }
}
