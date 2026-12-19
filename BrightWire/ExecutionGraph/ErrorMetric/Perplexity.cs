using BrightData;
using System;

namespace BrightWire.ExecutionGraph.ErrorMetric
{
    /// <summary>
    /// Perplexity: the exponential of the cross entropy error (the inverse probability of the target)
    /// https://en.wikipedia.org/wiki/Perplexity
    /// </summary>
    /// <remarks>
    /// Wraps another metric and reports exp(Compute) per sample. Note that averaging per-sample
    /// perplexities (as the training engine does) yields the arithmetic mean, whereas the standard
    /// corpus perplexity is the exponential of the mean cross entropy - use the Perplexity extension
    /// over a sequence of execution results for that.
    /// </remarks>
    internal class Perplexity(IErrorMetric inner) : IErrorMetric
    {
        public IMatrix<float> CalculateErrorSignal(IMatrix<float> output, IMatrix<float> targetOutput)
            => inner.CalculateErrorSignal(output, targetOutput);

        public float Compute(IReadOnlyVector<float> output, IReadOnlyVector<float> targetOutput)
            => MathF.Exp(inner.Compute(output, targetOutput));

        public float Compute(float[] output, float[] targetOutput)
            => MathF.Exp(inner.Compute(output, targetOutput));

        public bool DisplayAsPercentage => false;
    }
}