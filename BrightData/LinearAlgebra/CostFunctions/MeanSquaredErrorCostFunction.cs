using System;
using System.Numerics;

namespace BrightData.LinearAlgebra.CostFunctions
{
    /// <summary>
    /// Mean squared error cost function for regression problems. The cost is scaled by 0.5
    /// (0.5 * mean((expected - predicted)^2)) so that differentiating the quadratic term
    /// simply yields the difference.
    /// </summary>
    /// <typeparam name="T">Numeric type (typically float or double)</typeparam>
    internal class MeanSquaredErrorCostFunction<T>(LinearAlgebraProvider<T> lap) : ICostFunction<T> 
        where T: unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        /// <summary>
        /// Calculates the half mean squared error (0.5 * mean((expected - predicted)^2))
        /// between predicted and expected values.
        /// </summary>
        /// <param name="predicted">Predicted values</param>
        /// <param name="expected">Expected values</param>
        /// <returns>Mean squared error value</returns>
        public T Cost(IReadOnlyNumericSegment<T> predicted, IReadOnlyNumericSegment<T> expected)
        {
            if (predicted.Size != expected.Size)
                throw new ArgumentException("Predicted and expected segments must have the same size");

            // Calculate difference and square it in a more efficient manner
            using var difference = lap.Subtract(expected, predicted);
            using var squaredDifference = lap.Squared(difference);
            using var result = lap.Multiply(squaredDifference, T.CreateSaturating(0.5f));
            return lap.Average(result);
        }

        /// <summary>
        /// Calculates the gradient of mean squared error with respect to predicted values, returned
        /// as a per-element error signal: (expected - predicted), pointing in the direction that
        /// reduces the cost when added to the predictions. The signal is not normalised by the
        /// segment size - batch scaling is absorbed by the learning rate.
        /// </summary>
        /// <param name="predicted">Predicted values</param>
        /// <param name="expected">Expected values</param>
        /// <returns>Gradient vector</returns>
        public IReadOnlyNumericSegment<T> Gradient(IReadOnlyNumericSegment<T> predicted, IReadOnlyNumericSegment<T> expected)
        {
            if (predicted.Size != expected.Size)
                throw new ArgumentException("Predicted and expected segments must have the same size");

            return lap.Subtract(expected, predicted);
        }
    }
}
