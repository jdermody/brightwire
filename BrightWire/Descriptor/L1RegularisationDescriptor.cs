using System;
using BrightWire.ExecutionGraph.GradientDescent;

namespace BrightWire.Descriptor
{
    /// <summary>
    /// Creates L1 regularisation
    /// </summary>
    internal sealed class L1RegularisationDescriptor : ICreateGradientDescent
    {
        readonly float _lambda;

        public L1RegularisationDescriptor(float lambda)
        {
            if (lambda < 0 || float.IsNaN(lambda))
                throw new ArgumentOutOfRangeException(nameof(lambda), lambda, "Lambda must be greater than or equal to 0");
            _lambda = lambda;
        }

        public IGradientDescentOptimisation Create(IPropertySet propertySet)
        {
            return new L1Regularisation(_lambda);
        }
    }
}
