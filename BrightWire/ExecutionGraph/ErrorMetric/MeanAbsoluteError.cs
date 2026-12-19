using BrightData;
using BrightData.LinearAlgebra;
using System;

namespace BrightWire.ExecutionGraph.ErrorMetric
{
    /// <summary>
    /// Mean absolute error (L1) for regression problems
    /// https://en.wikipedia.org/wiki/Error_function#Mean_absolute_error
    /// </summary>
    /// <remarks>
    /// The loss math is delegated to the mean absolute error cost function. NaNs are deliberately
    /// not sanitised - they propagate so that degenerated networks can be detected by callers.
    /// </remarks>
    internal class MeanAbsoluteError : IErrorMetric
    {
        // Scalar evaluation runs on the host with a dedicated CPU provider: these overloads score
        // individual vectors while testing, and pushing tiny vectors through the GPU would cost more
        // in host/device copies and kernel launches than the math itself. The cost function class is
        // unchanged, so the loss keeps a single definition across the library.
        readonly LinearAlgebraProvider<float> _lap;
        readonly LinearAlgebraProvider<float> _hostLap;
        readonly ICostFunction<float> _costFunction;

        public MeanAbsoluteError(LinearAlgebraProvider<float> lap)
        {
            // the error signal drives backpropagation, so it stays on the training provider
            _lap = lap;
            _hostLap = new LinearAlgebraProvider<float>(lap.Context);
            _costFunction = _hostLap.CreateMeanAbsoluteErrorCostFunction();
        }

        public IMatrix<float> CalculateErrorSignal(IMatrix<float> output, IMatrix<float> targetOutput)
        {
            // Per-element error signal: the sign of (target - output), matching the cost function's
            // gradient - a bounded signal pointing from the output towards the target
            using var difference = targetOutput.Subtract(output);
            var signal = difference.ReadOnlySegment.MapParallel(diff => MathF.Sign(diff));
            return _lap.CreateMatrix(output.RowCount, output.ColumnCount, signal);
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