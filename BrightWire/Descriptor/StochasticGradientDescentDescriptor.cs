using BrightWire.ExecutionGraph.GradientDescent;

namespace BrightWire.Descriptor
{
    /// <summary>
    /// Creates a vanilla stochastic gradient descent optimisation
    /// </summary>
    internal sealed class StochasticGradientDescentDescriptor : ICreateGradientDescent
    {
        public IGradientDescentOptimisation Create(IPropertySet propertySet)
        {
            return new StochasticGradientDescent();
        }
    }
}