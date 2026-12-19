using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using CommunityToolkit.HighPerformance;

namespace BrightData.LinearAlgebra.VectorIndexing.IndexStrategy
{
    /// <summary>
    /// Brute force index that compares a query against every vector in the set.
    /// </summary>
    internal class FlatVectorIndex<T>(IStoreVectors<T> storage, DistanceMetric distanceMetric) : IVectorIndex<T>
        where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        bool _disposed;

        public IStoreVectors<T> Storage { get; } = storage;
        public uint Add(ReadOnlySpan<T> vector) => Storage.Add(vector);

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            Storage.Dispose();
        }

        public IEnumerable<uint> Rank(ReadOnlySpan<T> vector)
        {
            // ReadOnlySpan<T> is a ref struct and cannot be used in a yield-return method.
            // Compute results eagerly and return the array directly.
            return ComputeRankedIndices(vector);
        }

        // Compute distances, sort by distance, and return sorted indices (skipping NaN).
        // Returns every vector in the set (minus any NaN distances), nearest first.
        uint[] ComputeRankedIndices(ReadOnlySpan<T> vector)
        {
            var size = Storage.Size;
            var distances = new T[size];
            var indices = new uint[size];

            // Copy to array so it can be captured by the lambda callback.
            var vectorArray = vector.ToArray();

            for (var i = 0U; i < size; i++)
                indices[i] = i;

            Storage.ForEach((x, i) => distances[i] = x.FindDistance(vectorArray, distanceMetric));
            Array.Sort(distances, indices, 0, (int)size);

            // Array.Sort places NaN distances last; compact the valid indices in place
            // to avoid a second allocation.
            var valid = 0;
            for (var i = 0; i < (int)size; i++) {
                if (!T.IsNaN(distances[i]))
                    indices[valid++] = indices[i];
            }

            if (valid == (int)size)
                return indices;

            var result = new uint[valid];
            Array.Copy(indices, result, valid);
            return result;
        }

        /// <inheritdoc />
        /// <remarks>
        /// Returns one index per input vector: the index of the vector in the set that is
        /// closest to the corresponding input. Throws <see cref="InvalidOperationException"/>
        /// when the set is empty.
        /// </remarks>
        public uint[] Closest(ReadOnlyMemory<T>[] vector)
        {
            if (vector.Length == 0)
                return Array.Empty<uint>();

            var size = (int)Storage.Size;
            if (size == 0)
                throw new InvalidOperationException("Index is empty.");

            // Row j of the distance matrix holds the distances from input vector j
            // to every vector in the set.
            var distance = GetDistance(vector);

            var ret = new uint[vector.Length];
            // Span2D is a ref struct and cannot be captured by the lambda, so it is
            // created per iteration over the captured distance array.
            Parallel.For(0, vector.Length, j => ret[j] = ((ReadOnlySpan<T>)distance.AsSpan2D().GetRowSpan(j)).MinimumIndex());
            return ret;
        }

        /// <summary>
        /// Find distance between each input vector and each vector in the set
        /// </summary>
        /// <param name="vector">Input vectors</param>
        /// <returns>Matrix where row j holds the distances from input vector j to every stored vector</returns>
        T[,] GetDistance(ReadOnlyMemory<T>[] vector)
        {
            var size = (int)Storage.Size;
            var ret = new T[vector.Length, size];
            Parallel.For(0, vector.Length * size, i =>
            {
                var vectorIndex = (uint)i / (uint)size;
                var dataIndex = (uint)i % (uint)size;
                ret[vectorIndex, dataIndex] = Storage[dataIndex].FindDistance(vector[vectorIndex].Span, distanceMetric);
            });
            return ret;
        }
    }
}
