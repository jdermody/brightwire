using BrightData.Helper;
using System;
using System.Numerics;

namespace BrightData.LinearAlgebra.CostFunctions
{
    /// <summary>
    /// Mean absolute error (L1) cost function for regression problems. A robust alternative to
    /// mean squared error that is less sensitive to outliers.
    /// </summary>
    /// <typeparam name="T">Numeric type (typically float or double)</typeparam>
    internal class MeanAbsoluteErrorCostFunction<T>(LinearAlgebraProvider<T> lap) : ICostFunction<T>
        where T: unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        /// <summary>
        /// Calculates the mean absolute error (mean(|expected - predicted|)) between predicted and expected values.
        /// </summary>
        /// <param name="predicted">Predicted values</param>
        /// <param name="expected">Expected values</param>
        /// <returns>Mean absolute error value</returns>
        public T Cost(IReadOnlyNumericSegment<T> predicted, IReadOnlyNumericSegment<T> expected)
        {
            if (predicted.Size != expected.Size)
                throw new ArgumentException("Predicted and expected segments must have the same size");

            using var difference = lap.Subtract(expected, predicted);
            using var absoluteDifference = lap.Abs(difference);
            return lap.Average(absoluteDifference);
        }

        /// <summary>
        /// Calculates the gradient of mean absolute error with respect to predicted values, returned
        /// as a per-element error signal: the sign of (expected - predicted), pointing from the
        /// prediction towards the expected value. The bounded signal is less sensitive to outliers
        /// than the mean squared error signal.
        /// </summary>
        /// <param name="predicted">Predicted values</param>
        /// <param name="expected">Expected values</param>
        /// <returns>Gradient vector</returns>
        public IReadOnlyNumericSegment<T> Gradient(IReadOnlyNumericSegment<T> predicted, IReadOnlyNumericSegment<T> expected)
        {
            if (predicted.Size != expected.Size)
                throw new ArgumentException("Predicted and expected segments must have the same size");

            using var difference = lap.Subtract(expected, predicted);
            return difference.MapParallel(diff => Math<T>.Sign(diff));
        }
    }
}