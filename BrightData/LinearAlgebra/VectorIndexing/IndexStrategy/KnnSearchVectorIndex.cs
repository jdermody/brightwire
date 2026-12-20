using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using BrightData.Types;

namespace BrightData.LinearAlgebra.VectorIndexing.IndexStrategy
{
    /// <summary>
    /// Index that delegates nearest-neighbour queries to an external KNN search provider
    /// (for example a ball tree or KD tree) built lazily over the vector storage.
    /// </summary>
    /// <remarks>
    /// Thread safety: the search provider is created once under a lock and reused; additions
    /// invalidate it under the same lock so the next query rebuilds it. Query methods may be
    /// called concurrently with each other but serialize against <see cref="Add"/>.
    /// </remarks>
    internal class KnnSearchVectorIndex<T>(IStoreVectors<T> vectors, Func<IStoreVectors<T>, ISupportKnnSearch<T>> creator) : IVectorIndex<T>
        where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        /// <summary>
        /// Maximum number of results returned by <see cref="Rank"/>, dictated by the
        /// fixed-size sorted array used to collect them.
        /// </summary>
        const uint MaxRankResults = 32;

        volatile ISupportKnnSearch<T>? _search = null;
        readonly Lock _lock = new();
        bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            vectors.Dispose();
        }

        public IStoreVectors<T> Storage => vectors;

        public uint Add(ReadOnlySpan<T> vector)
        {
            lock (_lock) {
                // Invalidate the lazily built search so the next query rebuilds it
                // over the updated storage.
                _search = null;
                return Storage.Add(vector);
            }
        }

        /// <inheritdoc />
        /// <remarks>
        /// Returns at most <see cref="MaxRankResults"/> indices, ranked by the distance
        /// reported by the underlying search provider (nearest first). The provider may
        /// return fewer results if the set contains fewer vectors.
        /// </remarks>
        public IEnumerable<uint> Rank(ReadOnlySpan<T> vector)
        {
            var results = GetSearch().KnnSearch<FixedSizeSortedAscending32Array<uint, T>>(vector);
            return results.EnumerateValues<uint, FixedSizeSortedAscending32Array<uint, T>, T>();
        }

        /// <inheritdoc />
        /// <remarks>
        /// Returns one index per input vector: the index of the vector in the set reported
        /// by the search provider as nearest to the corresponding input. Executed sequentially
        /// because search providers are not guaranteed to be safe for concurrent queries.
        /// Throws <see cref="InvalidOperationException"/> when the set is empty.
        /// </remarks>
        public uint[] Closest(ReadOnlyMemory<T>[] vector)
        {
            if (vector.Length == 0)
                return Array.Empty<uint>();

            if (Storage.Size == 0)
                throw new InvalidOperationException("Index is empty.");

            var search = GetSearch();
            var ret = new uint[vector.Length];
            for (var i = 0; i < vector.Length; i++) {
                var results = search.KnnSearch<FixedSizeSortedAscending1Array<uint, T>>(vector[i].Span);
                if (!results.TryGetMinValue(out var bestIndex))
                    throw new InvalidOperationException("Search provider returned no results for a non-empty index.");
                ret[i] = bestIndex;
            }
            return ret;
        }

        ISupportKnnSearch<T> GetSearch()
        {
            var search = _search;
            if (search is null) {
                lock (_lock) {
                    search = _search ??= creator(Storage);
                }
            }
            return search;
        }
    }
}
