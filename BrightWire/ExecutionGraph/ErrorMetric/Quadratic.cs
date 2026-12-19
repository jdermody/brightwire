using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.ExecutionGraph.ErrorMetric
{
    /// <summary>
    /// Quadratic error (half mean squared error)
    /// https://en.wikipedia.org/wiki/Mean_squared_error#Loss_function
    /// </summary>
    /// <remarks>
    /// The loss math is delegated to the mean squared error cost function so that there is a
    /// single definition of the quadratic loss across the library: the reported error is
    /// 0.5 * mean((output - target)^2) per sample. NaNs are deliberately not sanitised - they
    /// propagate so that degenerated networks can be detected by callers.
    /// </remarks>
    internal class Quadratic : IErrorMetric
    {
        // Scalar evaluation runs on the host with a dedicated CPU provider: these overloads score
        // individual vectors while testing, and pushing tiny vectors through the GPU would cost more
        // in host/device copies and kernel launches than the math itself. The cost function class is
        // unchanged, so the loss keeps a single definition across the library.
        readonly LinearAlgebraProvider<float> _hostLap;
        readonly ICostFunction<float> _costFunction;

        public Quadratic(LinearAlgebraProvider<float> lap)
        {
            _hostLap = new LinearAlgebraProvider<float>(lap.Context);
            _costFunction = _hostLap.CreateMeanSquaredErrorCostFunction();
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
