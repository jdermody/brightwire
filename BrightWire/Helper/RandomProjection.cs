using System;
using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.Helper
{
    /// <summary>
    /// Implements random projection
    /// </summary>
    internal class RandomProjection : IRandomProjection, IHaveSize, IHaveLinearAlgebraProvider<float>
    {
        public RandomProjection(LinearAlgebraProvider<float> lap, uint fixedSize, uint reducedSize, int sparsity = 3)
        {
            LinearAlgebraProvider = lap;
            Size = reducedSize;

            // Sparse random projection: sample from {-1, 0, +1} with probabilities [1/(2s), 1 - 1/s, 1/(2s)]
            // where s is the sparsity, and scale by sqrt(3) so that each entry has unit variance
            var c1 = MathF.Sqrt(3);
            var distribution = lap.Context.CreateCategoricalDistribution([1.0f / (2f * sparsity), 1f - (1.0f / sparsity), 1.0f / (2f * sparsity)]);
            Matrix = LinearAlgebraProvider.CreateMatrix(fixedSize, reducedSize, (_, _) => (distribution.Sample() - 1f) * c1);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (disposing)
                Matrix.Dispose();
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        public LinearAlgebraProvider<float> LinearAlgebraProvider { get; }
	    public uint Size { get; }
		public IMatrix<float> Matrix { get; }

	    public IVector<float> Compute(IVector<float> vector)
        {
            using var m = vector.Reshape(1, null);
            using var m2 = m.Multiply(Matrix);
            return LinearAlgebraProvider.CreateVector(m2.GetRow(0));
        }

        public IMatrix<float> Compute(IMatrix<float> matrix)
        {
            return matrix.Multiply(Matrix);
        }
    }
}
