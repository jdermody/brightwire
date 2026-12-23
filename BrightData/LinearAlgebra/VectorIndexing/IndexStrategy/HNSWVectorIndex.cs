using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using BrightData.Helper.Vectors;
using BrightData.LinearAlgebra.VectorIndexing.Storage;
using BrightData.Types;
using BrightData.Types.Graph;
using BrightData.Types.Graph.Helper;

namespace BrightData.LinearAlgebra.VectorIndexing.IndexStrategy
{
    /// <summary>
    /// Approximate nearest neighbour index backed by a Hierarchical Navigation Small World
    /// (HNSW) graph. Search quality is approximate: results are found by greedy graph
    /// traversal rather than exhaustive comparison.
    /// </summary>
    /// <remarks>
    /// Thread safety: additions take an exclusive write lock on the graph; queries take a
    /// shared read lock, so multiple queries may run concurrently (including the parallel
    /// queries in <see cref="Closest"/>) but are excluded while a vector is being added.
    /// </remarks>
    internal class HNSWVectorIndex<T>(BrightDataContext context, IStoreVectors<T> storage, int numLayers = 5, DistanceMetric distanceMetric = DistanceMetric.Cosine, T? ml = null) : IVectorIndex<T>
        where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        /// <summary>
        /// Number of breadth-first neighbours expanded per nearest neighbour found by
        /// <see cref="Rank"/> to improve recall.
        /// </summary>
        const int BfsExpansionPerResult = 4;

        /// <summary>
        /// Maximum number of results returned by <see cref="Rank"/>, dictated by the
        /// fixed-size sorted array used to collect them.
        /// </summary>
        const uint MaxRankResults = 32;

        readonly HierarchicalNavigationSmallWorldGraph<GraphNodeIndex, T, FixedSizeSortedAscending16Array<uint, T>, FixedSizeSortedAscending32Array<uint, T>> _graph = new(context, numLayers, ml ?? T.One);
        readonly VectorDistanceCache<T> _distanceCache = new(storage, distanceMetric);
        readonly ReaderWriterLockSlim _lock = new();
        int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            _lock.Dispose();
            Storage.Dispose();
        }

        public IStoreVectors<T> Storage { get; } = storage;

        public uint Add(ReadOnlySpan<T> vector)
        {
            _lock.EnterWriteLock();
            try {
                // Commit to storage first so the graph never gets ahead of storage.
                var index = Storage.Add(vector);
                _graph.Add(_distanceCache, new GraphNodeIndex(index));
                return index;
            }
            finally {
                _lock.ExitWriteLock();
            }
        }

        /// <inheritdoc />
        /// <remarks>
        /// Approximate ranking: returns at most <see cref="MaxRankResults"/> indices, nearest
        /// first, combining the graph's KNN results with a small breadth-first expansion
        /// (<see cref="BfsExpansionPerResult"/> neighbours per result) to improve recall.
        /// Duplicates are removed. Throws <see cref="InvalidOperationException"/> when the
        /// index is empty.
        /// </remarks>
        public IEnumerable<uint> Rank(ReadOnlySpan<T> vector)
        {
            _lock.EnterReadLock();
            try {
                if (Storage.Size == 0)
                    throw new InvalidOperationException("Index is empty.");

                using var inMemoryStorage = new InMemoryVectorStorage<T>(_distanceCache.VectorSize, 1);
                var distanceCache = new VectorDistanceCache<T>(inMemoryStorage, distanceMetric, _distanceCache);
                var q = distanceCache.Add(vector);
                var w = _graph.KnnSearch(q, distanceCache);
                var ret = new FixedSizeSortedAscending32Array<uint, T>();

                for (var i = 0U; i < w.Size; i++) {
                    var (index, weight) = w[i];
                    ret.TryAdd(index, weight);
                    foreach (var (index2, weight2) in _graph.BreadthFirstSearch(index).Take(BfsExpansionPerResult))
                        ret.TryAdd(index2, weight2);
                }
                return ret.Values.ToArray();
            }
            finally {
                _lock.ExitReadLock();
            }
        }

        /// <inheritdoc />
        /// <remarks>
        /// Returns one index per input vector: the index of the graph's nearest neighbour
        /// to the corresponding input. Queries run in parallel under a shared read lock.
        /// Throws <see cref="InvalidOperationException"/> when the index is empty.
        /// </remarks>
        public uint[] Closest(ReadOnlyMemory<T>[] vector)
        {
            if (vector.Length == 0)
                return Array.Empty<uint>();

            _lock.EnterReadLock();
            try {
                if (Storage.Size == 0)
                    throw new InvalidOperationException("Index is empty.");

                var ret = new uint[vector.Length];
                var vectorIndices = new uint[vector.Length];
                using var inMemoryStorage = new InMemoryVectorStorage<T>(_distanceCache.VectorSize, (uint)vector.Length);
                var distanceCache = new VectorDistanceCache<T>(inMemoryStorage, distanceMetric, _distanceCache);
                var index = 0U;
                foreach (var item in vector)
                    vectorIndices[index++] = distanceCache.Add(item.Span);
                Parallel.For(0, ret.Length, i => {
                    var w = _graph.KnnSearch(vectorIndices[i], distanceCache);
                    if (w.Size == 0)
                        throw new InvalidOperationException("Graph search returned no results for a non-empty index.");
                    ret[i] = w[0].Value;
                });
                return ret;
            }
            finally {
                _lock.ExitReadLock();
            }
        }
    }
}
