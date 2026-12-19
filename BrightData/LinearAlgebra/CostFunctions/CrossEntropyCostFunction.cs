using BrightData.Helper;
using System;
using System.Numerics;

namespace BrightData.LinearAlgebra.CostFunctions
{
    /// <summary>
    /// Cross-entropy cost function for binary classification problems.
    /// </summary>
    /// <typeparam name="T">Numeric type (typically float or double)</typeparam>
    internal class CrossEntropyCostFunction<T>(LinearAlgebraProvider<T> lap) : ICostFunction<T>
        where T: unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        /// <summary>
        /// Calculates the cross-entropy loss between predicted and expected values.
        /// </summary>
        /// <param name="predicted">Predicted probability values</param>
        /// <param name="expected">Expected binary labels (0 or 1)</param>
        /// <returns>Cross-entropy loss value</returns>
        public T Cost(IReadOnlyNumericSegment<T> predicted, IReadOnlyNumericSegment<T> expected)
        {
            if (predicted.Size != expected.Size)
                throw new ArgumentException("Predicted and expected segments must have the same size");

            // Clamp predictions into the valid probability range so that values outside [0, 1]
            // cannot produce NaNs from the logarithms below. MapParallel evaluates on the host,
            // so the result is copied back onto the provider's device - GPU providers reject
            // host backed segments in the operations below. NaNs survive the clamp and propagate.
            using var clamped = lap.CreateSegment(predicted.MapParallel(p => p < T.Zero ? T.Zero : (p > T.One ? T.One : p)));

            using var ones = lap.CreateSegment(expected.Size, T.One);
            using var oneMinusExpected = lap.Subtract(ones, expected);
            using var oneMinusPredicted = lap.Subtract(ones, clamped);
            // Nudge the logarithm arguments away from zero so that predictions of exactly 0 or 1
            // produce a large but finite cost instead of a negative infinity
            lap.AddInPlace(oneMinusPredicted, Math<T>.AlmostZero);

            using var logOneMinusPredicted = lap.Log(oneMinusPredicted);
            using var predictedEpsilon = lap.Add(clamped, Math<T>.AlmostZero);
            using var logPredicted = lap.Log(predictedEpsilon);
            using var expectedTimesLogPredicted = lap.PointwiseMultiply(expected, logPredicted);
            using var oneMinusExpectedTimesLogOneMinusPredicted = lap.PointwiseMultiply(oneMinusExpected, logOneMinusPredicted);
            using var result = lap.Add(expectedTimesLogPredicted, oneMinusExpectedTimesLogOneMinusPredicted);
            var ret = lap.Average(result);
            return ret * T.NegativeOne;
        }

        /// <summary>
        /// Calculates the gradient of cross-entropy loss with respect to predicted values, returned
        /// as a per-element error signal (expected - predicted) pointing in the direction that
        /// reduces the cost.
        /// </summary>
        /// <param name="predicted">Predicted probability values</param>
        /// <param name="expected">Expected binary labels (0 or 1)</param>
        /// <returns>Gradient vector</returns>
        public IReadOnlyNumericSegment<T> Gradient(IReadOnlyNumericSegment<T> predicted, IReadOnlyNumericSegment<T> expected)
        {
            if (predicted.Size != expected.Size)
                throw new ArgumentException("Predicted and expected segments must have the same size");

            return lap.Subtract(expected, predicted);
        }
    }
}
