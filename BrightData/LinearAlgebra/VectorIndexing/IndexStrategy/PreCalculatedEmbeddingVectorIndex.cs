using BrightData.LinearAlgebra.VectorIndexing.Storage;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace BrightData.LinearAlgebra.VectorIndexing.IndexStrategy
{
    /// <summary>
    /// Index that stores input vectors via a linear transform (weight * vector + bias) and
    /// ranks the resulting embeddings with a flat index.
    /// </summary>
    /// <remarks>
    /// Thread safety: <see cref="Add"/> holds a lock so the embedding index and the vector
    /// storage are updated consistently with each other. Queries are not locked and may
    /// observe a set that is being updated concurrently.
    /// </remarks>
    internal class PreCalculatedEmbeddingVectorIndex<T>(
        IStoreVectors<T> storage, 
        IMatrix<T> weights, 
        IVector<T> bias, 
        DistanceMetric distanceMetric, 
        uint? capacity
    ) : IVectorIndex<T>
        where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        readonly FlatVectorIndex<T> _embeddingIndex = new(new InMemoryVectorStorage<T>(weights.ColumnCount, capacity), distanceMetric);
        readonly Lock _lock = new();
        bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _embeddingIndex.Dispose();
            weights.Dispose();
            bias.Dispose();
            Storage.Dispose();
        }

        public IStoreVectors<T> Storage { get; } = storage;

        public uint Add(ReadOnlySpan<T> vector)
        {
            lock (_lock) {
                // Commit to storage first so the embedding index never gets ahead of storage.
                var index = Storage.Add(vector);
                using var vector2 = weights.LinearAlgebraProvider.CreateVector(vector);
                using var matrix = vector2.Reshape(weights.RowCount, 1);
                using var projection = weights.TransposeThisAndMultiply(matrix);
                projection.AddInPlace(bias);
                _embeddingIndex.Add(projection.ReadOnlySegment.GetMemory().Span);
                return index;
            }
        }

        /// <inheritdoc />
        /// <remarks>
        /// Returns every vector in the set, ranked by distance between the embedding of the
        /// query and the embeddings of the stored vectors (nearest first).
        /// </remarks>
        public IEnumerable<uint> Rank(ReadOnlySpan<T> vector)
        {
            using var vector2 = weights.LinearAlgebraProvider.CreateVector(vector);
            using var matrix = vector2.Reshape(weights.RowCount, 1);
            using var projection = weights.TransposeThisAndMultiply(matrix);
            projection.AddInPlace(bias);
            return _embeddingIndex.Rank(projection.ReadOnlySegment.GetMemory().Span);
        }

        /// <inheritdoc />
        /// <remarks>
        /// Returns one index per input vector: the index of the vector whose embedding is
        /// closest to the input's embedding. Throws <see cref="InvalidOperationException"/>
        /// when the set is empty.
        /// </remarks>
        public uint[] Closest(ReadOnlyMemory<T>[] vector)
        {
            if (vector.Length == 0)
                return Array.Empty<uint>();

            var embeddings = new ReadOnlyMemory<T>[vector.Length];
            for (var i = 0; i < vector.Length; i++)
                embeddings[i] = Project(vector[i].Span);
            return _embeddingIndex.Closest(embeddings);
        }

        // Projects one vector to its embedding, returning a copy that outlives the
        // (disposed) projection tensor.
        ReadOnlyMemory<T> Project(ReadOnlySpan<T> vector)
        {
            using var vector2 = weights.LinearAlgebraProvider.CreateVector(vector);
            using var matrix = vector2.Reshape(weights.RowCount, 1);
            using var projection = weights.TransposeThisAndMultiply(matrix);
            projection.AddInPlace(bias);
            // Must copy: the projection tensor (and possibly its pooled buffer) is disposed
            // when this method returns, so a view into it would dangle.
            return new ReadOnlyMemory<T>(projection.ReadOnlySegment.ToNewArray());
        }
    }
}
