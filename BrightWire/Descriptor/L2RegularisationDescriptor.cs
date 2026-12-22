using System;
using BrightWire.ExecutionGraph.GradientDescent;

namespace BrightWire.Descriptor
{
    /// <summary>
    /// Creates L2 regularisation
    /// </summary>
    internal sealed class L2RegularisationDescriptor : ICreateGradientDescent
    {
        readonly float _lambda;

        public L2RegularisationDescriptor(float lambda)
        {
            if (lambda < 0 || float.IsNaN(lambda))
                throw new ArgumentOutOfRangeException(nameof(lambda), lambda, "Lambda must be greater than or equal to 0");
            _lambda = lambda;
        }

        public IGradientDescentOptimisation Create(IPropertySet propertySet)
        {
            return new L2Regularisation(_lambda);
        }
    }
}
