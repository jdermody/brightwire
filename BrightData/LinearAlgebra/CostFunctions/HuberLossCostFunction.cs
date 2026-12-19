using BrightData.Helper;
using System;
using System.Numerics;

namespace BrightData.LinearAlgebra.CostFunctions
{
    /// <summary>
    /// Huber loss cost function for robust regression that combines MSE and MAE.
    /// </summary>
    /// <typeparam name="T">Numeric type (typically float or double)</typeparam>
    /// <remarks>
    /// Creates a new Huber loss cost function with specified delta parameter.
    /// </remarks>
    /// <param name="lap">Linear algebra provider</param>
    /// <param name="delta">Delta parameter for the huber loss (default is 1.0)</param>
    internal class HuberLossCostFunction<T>(LinearAlgebraProvider<T> lap, T? delta) : ICostFunction<T>
        where T: unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        private readonly T _delta = delta ?? T.CreateSaturating(1.0f);
        private readonly T _half = T.CreateSaturating(0.5f);

        /// <summary>
        /// Calculates the huber loss between predicted and expected values.
        /// </summary>
        /// <param name="predicted">Predicted values</param>
        /// <param name="expected">Expected values</param>
        /// <returns>Huber loss value</returns>
        public T Cost(IReadOnlyNumericSegment<T> predicted, IReadOnlyNumericSegment<T> expected)
        {
            if (predicted.Size != expected.Size)
                throw new ArgumentException("Predicted and expected segments must have the same size");

            // Calculate the difference between prediction and actual
            using var difference = lap.Subtract(expected, predicted);
            
            // Calculate huber loss per element: 0.5 * x^2 if |x| <= delta else delta * (|x| - 0.5 * delta)
            using var ret = difference.MapParallel(diff => {
                var absDiff = T.Abs(diff);
                if (absDiff <= _delta)
                    // Quadratic loss for small errors: 0.5 * difference^2
                    return _half * diff * diff;
                // Linear loss for large errors: delta * (|difference| - 0.5 * delta)
                return _delta * (absDiff - _half * _delta);
            });

            // Return average loss
            return ret.ApplyReadOnlySpan(x => x.Average());
        }

        /// <summary>
        /// Calculates the gradient of huber loss with respect to predicted values, returned as a
        /// per-element error signal pointing from the prediction towards the expected value:
        /// proportional to the difference for small errors and capped at delta for large errors.
        /// </summary>
        /// <param name="predicted">Predicted values</param>
        /// <param name="expected">Expected values</param>
        /// <returns>Gradient vector</returns>
        public IReadOnlyNumericSegment<T> Gradient(IReadOnlyNumericSegment<T> predicted, IReadOnlyNumericSegment<T> expected)
        {
            if (predicted.Size != expected.Size)
                throw new ArgumentException("Predicted and expected segments must have the same size");

            // Calculate the difference between prediction and actual
            using var difference = lap.Subtract(expected, predicted);
            
            // Error signal (matching the MSE/cross-entropy convention: adding the signal to the
            // predictions reduces the cost):
            // +difference if |difference| <= delta else +sign(difference) * delta
            return difference.MapParallel(diff => {
                var absDiff = T.Abs(diff); // Calculate absolute value directly from diff
                if (absDiff <= _delta)
                    return diff;  // Error signal is +difference for small errors
                else
                    return Math<T>.Sign(diff) * _delta;  // Error signal is capped at delta for large errors
            });
        }
    }
}
