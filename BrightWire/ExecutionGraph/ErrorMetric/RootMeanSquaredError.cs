using BrightData;
using BrightData.LinearAlgebra;
using System;

namespace BrightWire.ExecutionGraph.ErrorMetric
{
    /// <summary>
    /// Root mean squared error for regression problems
    /// https://en.wikipedia.org/wiki/Error_function#Root-mean-square_error
    /// </summary>
    /// <remarks>
    /// Delegates to the mean squared error cost function - which is scaled by 0.5 - so the cost is
    /// doubled before the square root to yield the true root mean squared error. The error signal
    /// matches the quadratic family (target - output). NaNs are deliberately not sanitised - they
    /// propagate so that degenerated networks can be detected by callers.
    /// </remarks>
    internal class RootMeanSquaredError : IErrorMetric
    {
        // Scalar evaluation runs on the host with a dedicated CPU provider: these overloads score
        // individual vectors while testing, and pushing tiny vectors through the GPU would cost more
        // in host/device copies and kernel launches than the math itself. The cost function class is
        // unchanged, so the loss keeps a single definition across the library.
        readonly LinearAlgebraProvider<float> _hostLap;
        readonly ICostFunction<float> _costFunction;

        public RootMeanSquaredError(LinearAlgebraProvider<float> lap)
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
            return CalculateRmse(_costFunction.Cost(outputSegment, targetSegment));
        }

        public float Compute(float[] output, float[] targetOutput)
        {
            using var outputSegment = _hostLap.CreateSegment(output);
            using var targetSegment = _hostLap.CreateSegment(targetOutput);
            return CalculateRmse(_costFunction.Cost(outputSegment, targetSegment));
        }

        static float CalculateRmse(float halfMeanSquaredError)
        {
            // the cost function scales by 0.5: 2 * cost = mean((target - output)^2)
            return MathF.Sqrt(2f * halfMeanSquaredError);
        }

        public bool DisplayAsPercentage => false;
    }
}