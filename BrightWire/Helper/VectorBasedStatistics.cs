using System;
using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.Helper
{
	/// <summary>
	/// Calculate vector based statistics
	/// </summary>
	internal class VectorBasedStatistics(LinearAlgebraProvider<float> lap, uint size, float[]? mean, float[]? m2, uint count)
        : IHaveSize, IDisposable
    {
        public uint Size { get; } = size;
        public uint Count { get; private set; } = count;
        public IVector<float> Mean { get; } = mean != null ? lap.CreateVector(mean) : lap.CreateVector(size, 0f);
        public IVector<float> M2 { get; } = m2 != null ? lap.CreateVector(m2) : lap.CreateVector(size, 0f);

        /// <summary>
        /// Incorporates a new data point into the running statistics
        /// </summary>
        /// <param name="data">The data point to incorporate; must have a size matching <see cref="Size"/></param>
        public void Update(IVector<float> data)
		{
			++Count;
            using var delta = data.Subtract(Mean);
            using var diff = delta.Clone();
            diff.MultiplyInPlace(1f / Count);
            Mean.AddInPlace(diff);

            using var delta2 = data.Subtract(Mean);
            using var diff2 = delta.PointwiseMultiply(delta2);
            M2.AddInPlace(diff2);
        }

        /// <summary>
        /// Gets the (population) variance of the observed data
        /// </summary>
        /// <returns>A vector containing the variance; all zeros if no data has been observed</returns>
        public IVector<float> GetVariance()
        {
            if(Count == 0)
                return Mean.Clone().Multiply(0f);
            using var ret = M2.Clone();
            return ret.Multiply(1f / Count);
        }

        /// <summary>
        /// Gets the sample variance (Bessel's correction) of the observed data
        /// </summary>
        /// <remarks>
        /// Sample variance is only defined when at least two data points have been observed;
        /// a zero vector is returned otherwise.
        /// </remarks>
        /// <returns>A vector containing the sample variance; all zeros if fewer than two data points have been observed</returns>
        public IVector<float> GetSampleVariance()
        {
            if(Count < 2)
                return Mean.Clone().Multiply(0f);
            using var ret = M2.Clone();
            return ret.Multiply(1f / (Count-1));
        }

        public void Dispose()
        {
            Mean.Dispose();
            M2.Dispose();
        }
	}
}
