using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.ExecutionGraph.ErrorMetric
{
    /// <summary>
    /// Cross entropy error
    /// https://en.wikipedia.org/wiki/Cross_entropy#Cross-entropy_error_function_and_logistic_regression
    /// </summary>
    /// <remarks>
    /// The loss math is delegated to the cross entropy cost function so that there is a single
    /// definition of the logistic loss across the library: predictions are clamped to [0, 1] and
    /// the logarithm arguments are nudged by epsilon, so extreme outputs produce a large but
    /// finite error (rather than saturating at 1e20 via Constrain). NaNs are deliberately not
    /// sanitised - they propagate so that degenerated networks can be detected by callers.
    /// </remarks>
    internal class CrossEntropy : IErrorMetric
    {
        // Scalar evaluation runs on the host with a dedicated CPU provider: these overloads score
        // individual vectors while testing, and pushing tiny vectors through the GPU would cost more
        // in host/device copies and kernel launches than the math itself. The cost function class is
        // unchanged, so the loss keeps a single definition across the library.
        readonly LinearAlgebraProvider<float> _hostLap;
        readonly ICostFunction<float> _costFunction;

        public CrossEntropy(LinearAlgebraProvider<float> lap)
        {
            _hostLap = new LinearAlgebraProvider<float>(lap.Context);
            _costFunction = _hostLap.CreateCrossEntropyCostFunction();
        }

        public IMatrix<float> CalculateErrorSignal(IMatrix<float> output, IMatrix<float> targetOutput)
        {
            // Per-element error signal: identical to the cost function's gradient (target - output)
            return targetOutput.Subtract(output);
        }

        public float Compute(IReadOnlyVector<float> output, IReadOnlyVector<float> targetOutput)
        {
            using var outputSegment = _hostLap.CreateSegment(output.ReadOnlySegment);
            using var targetSegment = _hostLap.CreateSegment(targetOutput.ReadOnlySegment);
            return _costFunction.Cost(outputSegment, targetSegment);
        }

        public float Compute(float[] output, float[] targetOutput)
        {
            using var outputSegment = _hostLap.CreateSegment(output);
            using var targetSegment = _hostLap.CreateSegment(targetOutput);
            return _costFunction.Cost(outputSegment, targetSegment);
        }

        public bool DisplayAsPercentage => false;
    }
}
