using BrightData.Helper;
using System;
using System.Numerics;

namespace BrightData.LinearAlgebra.CostFunctions
{
    /// <summary>
    /// Categorical (softmax) cross-entropy cost function for multi-class classification problems.
    /// </summary>
    /// <typeparam name="T">Numeric type (typically float or double)</typeparam>
    /// <remarks>
    /// Segments are flattened batches where each sample occupies numClasses consecutive values
    /// (sample major, matching the column major layout of a numClasses x batchSize matrix).
    /// The cost is the mean over samples of -sum(expected * log(predicted)); predictions are
    /// clamped into [epsilon, 1] so that logarithms stay finite. The gradient is the per-element
    /// error signal (expected - predicted), matching the softmax link convention used by the
    /// other cost functions.
    /// </remarks>
    /// <param name="lap">Linear algebra provider</param>
    /// <param name="numClasses">Number of classes (the size of each sample's output vector)</param>
    internal class CategoricalCrossEntropyCostFunction<T>(LinearAlgebraProvider<T> lap, uint numClasses) : ICostFunction<T>
        where T: unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        /// <summary>
        /// Calculates the categorical cross-entropy loss between predicted distributions and expected values.
        /// </summary>
        /// <param name="predicted">Predicted probability distributions (flattened batch, numClasses values per sample)</param>
        /// <param name="expected">Expected values (one-hot or soft distributions, same layout)</param>
        /// <returns>Categorical cross-entropy loss value</returns>
        public T Cost(IReadOnlyNumericSegment<T> predicted, IReadOnlyNumericSegment<T> expected)
        {
            if (predicted.Size != expected.Size)
                throw new ArgumentException("Predicted and expected segments must have the same size");
            if (numClasses == 0)
                throw new ArgumentException("Number of classes must be greater than zero", nameof(numClasses));
            if (predicted.Size % numClasses != 0)
                throw new ArgumentException($"Predicted segment size must be a multiple of the number of classes ({numClasses})");

            // Clamp predictions into [epsilon, 1] so that the logarithms stay finite for extreme values.
            // MapParallel evaluates on the host, so the result is copied back onto the provider's device -
            // GPU providers reject host backed segments in the operations below. NaNs survive the clamp and
            // propagate.
            using var clamped = lap.CreateSegment(predicted.MapParallel(p => p < Math<T>.AlmostZero ? Math<T>.AlmostZero : (p > T.One ? T.One : p)));

            // Per-element term: expected * log(predicted)
            using var logs = lap.Log(clamped);
            using var terms = lap.PointwiseMultiply(expected, logs);

            // Sum the terms within each sample - columns of a numClasses x batchSize matrix match
            // the column major layout of the flattened segment - then average over samples
            var batchSize = predicted.Size / numClasses;
            using var matrix = lap.CreateMatrix(numClasses, batchSize, terms);
            using var sampleSums = matrix.ColumnSums();
            var ret = lap.Average(sampleSums.ReadOnlySegment);
            return ret * T.NegativeOne;
        }

        /// <summary>
        /// Calculates the gradient of categorical cross-entropy loss with respect to predicted values,
        /// returned as a per-element error signal (expected - predicted) pointing in the direction that
        /// reduces the cost.
        /// </summary>
        /// <param name="predicted">Predicted probability distributions</param>
        /// <param name="expected">Expected values (one-hot or soft distributions)</param>
        /// <returns>Gradient vector</returns>
        public IReadOnlyNumericSegment<T> Gradient(IReadOnlyNumericSegment<T> predicted, IReadOnlyNumericSegment<T> expected)
        {
            if (predicted.Size != expected.Size)
                throw new ArgumentException("Predicted and expected segments must have the same size");

            return lap.Subtract(expected, predicted);
        }
    }
}