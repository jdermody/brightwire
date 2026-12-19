using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using BrightData.LinearAlgebra.VectorIndexing.Storage;

namespace BrightData.LinearAlgebra.VectorIndexing.IndexStrategy
{
    /// <summary>
    /// Index that reduces dimensionality with a random projection and ranks the projected
    /// vectors with a flat index. Distance results are approximate: random projection
    /// preserves distances in expectation but not exactly.
    /// </summary>
    /// <remarks>
    /// Thread safety: <see cref="Add"/> holds a lock so the projection index and the vector
    /// storage are updated consistently with each other. Queries are not locked and may
    /// observe a set that is being updated concurrently.
    /// </remarks>
    internal class RandomProjectionVectorIndex<T> : IVectorIndex<T>
        where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        /// <summary>
        /// Scale factor for the sparse random projection entries. Entries are drawn from
        /// {-sqrt(3), 0, +sqrt(3)} (Achlioptas-style), which preserves inner products in expectation.
        /// </summary>
        static readonly float ProjectionScale = MathF.Sqrt(3f);

        readonly LinearAlgebraProvider<T> _lap;
        readonly IMatrix<T> _randomProjection;
        readonly FlatVectorIndex<T> _projectionIndex;
        readonly Lock _lock = new();
        bool _disposed;

        public RandomProjectionVectorIndex(LinearAlgebraProvider<T> lap, IStoreVectors<T> storage, uint projectionSize, DistanceMetric distanceMetric, uint? capacity, int s)
        {
            if (s < 1)
                throw new ArgumentOutOfRangeException(nameof(s), "Density parameter s must be at least 1.");

            _lap = lap;
            Storage = storage;
            _projectionIndex = new(new InMemoryVectorStorage<T>(projectionSize, capacity), distanceMetric);

            // Achlioptas-style sparse random projection: each entry is -sqrt(3), 0 or +sqrt(3)
            // with probabilities 1/(2s), 1 - 1/s, 1/(2s) respectively.
            var distribution = lap.Context.CreateCategoricalDistribution([1.0f / (2f * s), 1f - (1.0f / s), 1.0f / (2f * s)]);
            _randomProjection = lap.CreateMatrix(projectionSize, storage.VectorSize, (_, _) => T.CreateSaturating((distribution.Sample() - 1f) * ProjectionScale));
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _projectionIndex.Dispose();
            _randomProjection.Dispose();
            Storage.Dispose();
        }

        public IStoreVectors<T> Storage { get; }

        public uint Add(ReadOnlySpan<T> vector)
        {
            lock (_lock) {
                // Commit to storage first so the projection index never gets ahead of storage.
                var index = Storage.Add(vector);
                using var vector2 = _lap.CreateVector(vector);
                using var projection = _randomProjection.Multiply(vector2);
                _projectionIndex.Add(projection.ReadOnlySegment.GetMemory().Span);
                return index;
            }
        }

        /// <inheritdoc />
        /// <remarks>
        /// Returns every vector in the set, ranked by distance between random projections
        /// of the query and the stored vectors (nearest first). The ranking is approximate.
        /// </remarks>
        public IEnumerable<uint> Rank(ReadOnlySpan<T> vector)
        {
            using var vector2 = _lap.CreateVector(vector);
            using var projection = _randomProjection.Multiply(vector2);
            return _projectionIndex.Rank(projection.ReadOnlySegment.GetMemory().Span);
        }

        /// <inheritdoc />
        /// <remarks>
        /// Returns one index per input vector: the index of the vector whose projection is
        /// closest to the input's projection. Throws <see cref="InvalidOperationException"/>
        /// when the set is empty.
        /// </remarks>
        public uint[] Closest(ReadOnlyMemory<T>[] vector)
        {
            if (vector.Length == 0)
                return Array.Empty<uint>();

            return _projectionIndex.Closest(Project(vector));
        }

        ReadOnlyMemory<T>[] Project(ReadOnlyMemory<T>[] vectors) => [.. vectors.Select(x => {
            using var vector2 = _lap.CreateVector(x);
            using var projection = _randomProjection.Multiply(vector2);
            return new ReadOnlyMemory<T>(projection.ReadOnlySegment.ToNewArray());
        })];
    }
}
