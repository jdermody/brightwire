using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using BrightData.Helper;
using BrightData.LinearAlgebra.VectorIndexing.IndexStrategy;
using BrightData.LinearAlgebra.VectorIndexing.Storage;
using CommunityToolkit.HighPerformance.Buffers;

namespace BrightData.LinearAlgebra.VectorIndexing
{
    /// <summary>
    /// Represents a set of vectors
    /// </summary>
    public class VectorSet<T> : IHaveSize, IDisposable
        where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        readonly IVectorIndex<T> _index;
        bool _disposed;

        VectorSet(IVectorIndex<T> index) => _index = index;

        /// <summary>
        /// Creates a vector set with flat indexing (simplest approach for small data sets)
        /// </summary>
        /// <param name="vectorSize">Size of each vector in the set</param>
        /// <param name="distanceMetric">Distance metric for vector comparison</param>
        /// <param name="storageType">Storage type. On-disk storage is not supported here -
        /// use the <c>filePath</c> overload.</param>
        /// <param name="capacity">The expected number of vectors (optional)</param>
        /// <exception cref="NotSupportedException">Thrown when <paramref name="storageType"/> is
        /// <see cref="VectorStorageType.OnDisk"/>; use the overload that accepts a file path.</exception>
        public static VectorSet<T> CreateFlat(uint vectorSize, DistanceMetric distanceMetric = DistanceMetric.Cosine, VectorStorageType storageType = VectorStorageType.InMemory, uint? capacity = null)
        {
            var storage = GetStorage(storageType, vectorSize, capacity);
            return new(new FlatVectorIndex<T>(storage, distanceMetric));
        }

        /// <summary>
        /// Creates a vector set with flat indexing backed by on-disk vector storage
        /// </summary>
        /// <param name="vectorSize">Size of each vector in the set</param>
        /// <param name="filePath">Path of the file that stores the vectors</param>
        /// <param name="distanceMetric">Distance metric for vector comparison</param>
        /// <param name="capacity">The expected number of vectors (optional)</param>
        public static VectorSet<T> CreateFlat(uint vectorSize, string filePath, DistanceMetric distanceMetric = DistanceMetric.Cosine, uint? capacity = null)
        {
            var storage = GetStorage(VectorStorageType.OnDisk, vectorSize, capacity, filePath);
            return new(new FlatVectorIndex<T>(storage, distanceMetric));
        }

        /// <summary>
        /// Creates a vector set with random projection indexing (reduced dimensionality)
        /// </summary>
        /// <param name="lap">Linear algebra provider</param>
        /// <param name="vectorSize">Input vector size</param>
        /// <param name="projectionSize">Projection vector size</param>
        /// <param name="distanceMetric">Distance metric for vector comparison</param>
        /// <param name="storageType">Vector storage type. On-disk storage is not supported here -
        /// use the <c>filePath</c> overload.</param>
        /// <param name="capacity">The expected number of vectors (optional)</param>
        /// <param name="s">Density parameter (random projection); must be at least 1</param>
        /// <exception cref="NotSupportedException">Thrown when <paramref name="storageType"/> is
        /// <see cref="VectorStorageType.OnDisk"/>; use the overload that accepts a file path.</exception>
        public static VectorSet<T> CreateRandomProjection(LinearAlgebraProvider<T> lap, uint vectorSize, uint projectionSize, DistanceMetric distanceMetric = DistanceMetric.Cosine, VectorStorageType storageType = VectorStorageType.InMemory, uint? capacity = null, int s = 3)
        {
            var storage = GetStorage(storageType, vectorSize, capacity);
            return new(new RandomProjectionVectorIndex<T>(lap, storage, projectionSize, distanceMetric, capacity, s));
        }

        /// <summary>
        /// Creates a vector set with random projection indexing (reduced dimensionality)
        /// backed by on-disk vector storage
        /// </summary>
        /// <param name="lap">Linear algebra provider</param>
        /// <param name="filePath">Path of the file that stores the vectors</param>
        /// <param name="vectorSize">Input vector size</param>
        /// <param name="projectionSize">Projection vector size</param>
        /// <param name="distanceMetric">Distance metric for vector comparison</param>
        /// <param name="capacity">The expected number of vectors (optional)</param>
        /// <param name="s">Density parameter (random projection); must be at least 1</param>
        public static VectorSet<T> CreateRandomProjection(LinearAlgebraProvider<T> lap, string filePath, uint vectorSize, uint projectionSize, DistanceMetric distanceMetric = DistanceMetric.Cosine, uint? capacity = null, int s = 3)
        {
            var storage = GetStorage(VectorStorageType.OnDisk, vectorSize, capacity, filePath);
            return new(new RandomProjectionVectorIndex<T>(lap, storage, projectionSize, distanceMetric, capacity, s));
        }

        /// <summary>
        /// Creates a vector index that uses a Hierarchical Navigation Small World Graph
        /// </summary>
        /// <param name="context">Bright data context</param>
        /// <param name="vectorSize">Size of each input vector</param>
        /// <param name="distanceMetric">Distance metric</param>
        /// <param name="storageType">Vector storage type. On-disk storage is not supported here -
        /// use the <c>filePath</c> overload.</param>
        /// <param name="capacity">The expected number of vectors (optional)</param>
        /// <param name="layers">Number of layers in the HNSW graph</param>
        /// <exception cref="NotSupportedException">Thrown when <paramref name="storageType"/> is
        /// <see cref="VectorStorageType.OnDisk"/>; use the overload that accepts a file path.</exception>
        public static VectorSet<T> CreateHNSW(BrightDataContext context, uint vectorSize, DistanceMetric distanceMetric = DistanceMetric.Cosine, VectorStorageType storageType = VectorStorageType.InMemory, uint? capacity = null, int layers = 5)
        {
            var storage = GetStorage(storageType, vectorSize, capacity);
            return new(new HNSWVectorIndex<T>(context, storage, layers, distanceMetric));
        }

        /// <summary>
        /// Creates a vector index that uses a Hierarchical Navigation Small World Graph
        /// backed by on-disk vector storage
        /// </summary>
        /// <param name="context">Bright data context</param>
        /// <param name="filePath">Path of the file that stores the vectors</param>
        /// <param name="vectorSize">Size of each input vector</param>
        /// <param name="distanceMetric">Distance metric</param>
        /// <param name="capacity">The expected number of vectors (optional)</param>
        /// <param name="layers">Number of layers in the HNSW graph</param>
        public static VectorSet<T> CreateHNSW(BrightDataContext context, string filePath, uint vectorSize, DistanceMetric distanceMetric = DistanceMetric.Cosine, uint? capacity = null, int layers = 5)
        {
            var storage = GetStorage(VectorStorageType.OnDisk, vectorSize, capacity, filePath);
            return new(new HNSWVectorIndex<T>(context, storage, layers, distanceMetric));
        }

        /// <summary>
        /// Creates a vector set that uses a KNN search provider
        /// </summary>
        /// <param name="vectorSize">Size of each vector in the set</param>
        /// <param name="creator">Creates the KNN search provider over the vector storage</param>
        /// <param name="storageType">Vector storage type. On-disk storage is not supported here -
        /// use the <c>filePath</c> overload.</param>
        /// <param name="capacity">The expected number of vectors (optional)</param>
        /// <exception cref="NotSupportedException">Thrown when <paramref name="storageType"/> is
        /// <see cref="VectorStorageType.OnDisk"/>; use the overload that accepts a file path.</exception>
        public static VectorSet<T> CreateKnnSearch(uint vectorSize, Func<IReadOnlyVectorStore<T>, ISupportKnnSearch<T>> creator, VectorStorageType storageType = VectorStorageType.InMemory, uint? capacity = null)
        {
            var storage = GetStorage(storageType, vectorSize, capacity);
            return new(new KnnSearchVectorIndex<T>(storage, creator));
        }

        /// <summary>
        /// Creates a vector set that uses a KNN search provider backed by on-disk vector storage
        /// </summary>
        /// <param name="vectorSize">Size of each vector in the set</param>
        /// <param name="filePath">Path of the file that stores the vectors</param>
        /// <param name="creator">Creates the KNN search provider over the vector storage</param>
        /// <param name="capacity">The expected number of vectors (optional)</param>
        public static VectorSet<T> CreateKnnSearch(uint vectorSize, string filePath, Func<IReadOnlyVectorStore<T>, ISupportKnnSearch<T>> creator, uint? capacity = null)
        {
            var storage = GetStorage(VectorStorageType.OnDisk, vectorSize, capacity, filePath);
            return new(new KnnSearchVectorIndex<T>(storage, creator));
        }

        /// <summary>
        /// Creates a vector index that stores vectors via a linear transform
        /// </summary>
        /// <param name="weight">Embedding weights</param>
        /// <param name="bias">Embedding bias</param>
        /// <param name="distanceMetric">Distance metric</param>
        /// <param name="storageType">Vector storage type. On-disk storage is not supported here -
        /// use the <c>filePath</c> overload.</param>
        /// <param name="capacity">The expected number of vectors (optional)</param>
        /// <exception cref="NotSupportedException">Thrown when <paramref name="storageType"/> is
        /// <see cref="VectorStorageType.OnDisk"/>; use the overload that accepts a file path.</exception>
        public static VectorSet<T> CreateFromPreCalculatedEmbedding(IMatrix<T> weight, IVector<T> bias, DistanceMetric distanceMetric = DistanceMetric.Cosine, VectorStorageType storageType = VectorStorageType.InMemory, uint? capacity = null)
        {
            var storage = GetStorage(storageType, weight.RowCount, capacity);
            return new(new PreCalculatedEmbeddingVectorIndex<T>(storage, weight, bias, distanceMetric, capacity));
        }

        /// <summary>
        /// Creates a vector index that stores vectors via a linear transform, with the input
        /// vectors persisted to disk
        /// </summary>
        /// <param name="weight">Embedding weights</param>
        /// <param name="bias">Embedding bias</param>
        /// <param name="filePath">Path of the file that stores the vectors</param>
        /// <param name="distanceMetric">Distance metric</param>
        /// <param name="capacity">The expected number of vectors (optional)</param>
        public static VectorSet<T> CreateFromPreCalculatedEmbedding(IMatrix<T> weight, IVector<T> bias, string filePath, DistanceMetric distanceMetric = DistanceMetric.Cosine, uint? capacity = null)
        {
            var storage = GetStorage(VectorStorageType.OnDisk, weight.RowCount, capacity, filePath);
            return new(new PreCalculatedEmbeddingVectorIndex<T>(storage, weight, bias, distanceMetric, capacity));
        }

        /// <summary>
        /// Creates a vector index that compresses vectors to bit vectors
        /// in which positive numbers are set as 1 and values equal or less than zero are false
        /// </summary>
        /// <param name="vectorSize">Size of each vector in the set</param>
        /// <param name="storageType">Vector storage type. On-disk storage is not supported here -
        /// use the <c>filePath</c> overload.</param>
        /// <param name="capacity">The expected number of vectors (optional)</param>
        /// <exception cref="NotSupportedException">Thrown when <paramref name="storageType"/> is
        /// <see cref="VectorStorageType.OnDisk"/>; use the overload that accepts a file path.</exception>
        public static VectorSet<T> CreateBitCompressionIndex(uint vectorSize, VectorStorageType storageType = VectorStorageType.InMemory, uint? capacity = null)
        {
            var storage = GetStorage(storageType, vectorSize, capacity);
            return new(new BitVectorIndex<T>(storage));
        }

        /// <summary>
        /// Creates a vector index that compresses vectors to bit vectors
        /// in which positive numbers are set as 1 and values equal or less than zero are false,
        /// with the input vectors persisted to disk
        /// </summary>
        /// <param name="vectorSize">Size of each vector in the set</param>
        /// <param name="filePath">Path of the file that stores the vectors</param>
        /// <param name="capacity">The expected number of vectors (optional)</param>
        public static VectorSet<T> CreateBitCompressionIndex(uint vectorSize, string filePath, uint? capacity = null)
        {
            var storage = GetStorage(VectorStorageType.OnDisk, vectorSize, capacity, filePath);
            return new(new BitVectorIndex<T>(storage));
        }

        /// <summary>
        /// Creates vector storage
        /// </summary>
        /// <param name="storageType">Storage type</param>
        /// <param name="vectorSize">Size of each input vector</param>
        /// <param name="capacity">The expected number of vectors (optional)</param>
        /// <param name="filePath">File path for disk-based storage (required when storageType is OnDisk)</param>
        /// <exception cref="NotSupportedException">Thrown when storageType is OnDisk and no file path is supplied</exception>
        public static IStoreVectors<T> GetStorage(VectorStorageType storageType, uint vectorSize, uint? capacity, string? filePath = null) => storageType switch {
            VectorStorageType.InMemory => new InMemoryVectorStorage<T>(vectorSize, capacity),
            VectorStorageType.OnDisk => new DiskBasedVectorStorage<T>(filePath ?? throw new NotSupportedException("On-disk storage requires a file path; use an overload of GetStorage (or a VectorSet factory) that accepts a filePath."), vectorSize),
            _ => throw new NotSupportedException()
        };

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _index.Dispose();
        }

        /// <summary>
        /// Size of each vector
        /// </summary>
        public uint VectorSize => _index.Storage.VectorSize;

        /// <summary>
        /// Vector storage
        /// </summary>
        public IStoreVectors<T> Storage => _index.Storage;

        /// <summary>
        /// Adds a vector to the set
        /// </summary>
        /// <param name="vector"></param>
        /// <returns></returns>
        public uint Add(IReadOnlyVector<T> vector)
        {
            var temp = SpanOwner<T>.Empty;
            var wasTempUsed = false;
            try {
                var span = vector.GetSpan(ref temp, out wasTempUsed);
                return _index.Add(span);
            }
            finally {
                if (wasTempUsed)
                    temp.Dispose();
            }
        }

        /// <summary>
        /// Adds a segment to the set
        /// </summary>
        /// <param name="segment"></param>
        /// <returns></returns>
        public uint Add(IReadOnlyNumericSegment<T> segment)
        {
            var temp = SpanOwner<T>.Empty;
            var wasTempUsed = false;
            try {
                var span = segment.GetSpan(ref temp, out wasTempUsed);
                return _index.Add(span);
            }
            finally {
                if (wasTempUsed)
                    temp.Dispose();
            }
        }

        /// <summary>
        /// Adds a vector span to the set
        /// </summary>
        /// <param name="span"></param>
        /// <returns></returns>
        public uint Add(ReadOnlySpan<T> span) => _index.Add(span);

        /// <summary>
        /// Adds a vector as memory to the set
        /// </summary>
        /// <param name="memory"></param>
        /// <returns></returns>
        public uint Add(ReadOnlyMemory<T> memory) => _index.Add(memory.Span);

        /// <summary>
        /// Adds a collection of vectors to the set
        /// </summary>
        /// <param name="vectors"></param>
        /// <returns></returns>
        public uint[] Add(params IReadOnlyCollection<IReadOnlyVector<T>> vectors)
        {
            var ret = new uint[vectors.Count];
            var index = 0;
            foreach(var item in vectors)
                ret[index++] = Add(item);
            return ret;
        }

        /// <summary>
        /// Returns a specified vector
        /// </summary>
        /// <param name="index"></param>
        /// <returns></returns>
        public ReadOnlySpan<T> Get(uint index) => _index.Storage[index];

        /// <summary>
        /// Returns a list of vector indices ranked by the distance between that vector and a comparison vector,
        /// from nearest to farthest. Approximate indexing strategies (KNN search providers, HNSW) may return
        /// fewer indices than the set contains.
        /// </summary>
        /// <param name="vector"></param>
        /// <returns></returns>
        public IEnumerable<uint> Rank(IReadOnlyVector<T> vector)
        {
            var temp = SpanOwner<T>.Empty;
            var wasTempUsed = false;
            try {
                var span = vector.GetSpan(ref temp, out wasTempUsed);
                return _index.Rank(span);
            }
            finally {
                if (wasTempUsed)
                    temp.Dispose();
            }
        }

        /// <summary>
        /// Ranks the input vector and returns the closest vectors in the set, from nearest to farthest.
        /// Approximate indexing strategies (KNN search providers, HNSW) may return fewer indices
        /// than the set contains.
        /// </summary>
        /// <param name="span">Input vector</param>
        /// <returns></returns>
        public IEnumerable<uint> Rank(ReadOnlySpan<T> span) => _index.Rank(span);

        /// <summary>
        /// Returns the index of the closest vector in the set to each of the supplied vectors.
        /// The result array has one entry per input vector.
        /// </summary>
        /// <param name="vector">Input vectors</param>
        /// <returns>An array whose length equals the number of input vectors, where each element
        /// is the index (in the set) of the vector closest to the corresponding input.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the set is empty.</exception>
        public uint[] Closest(params IEnumerable<IReadOnlyVector<T>> vector)
        {
            var memoryArray = vector.Select(x => x.ReadOnlySegment.GetMemory()).ToArray();
            return _index.Closest(memoryArray);
        }

        /// <summary>
        /// Creates an average vector from the specified vectors
        /// </summary>
        /// <param name="vectorIndices">Indices of the vectors to combine</param>
        /// <returns></returns>
        public T[] GetAverage(params IEnumerable<uint> vectorIndices)
        {
            using var aggregate = SpanAggregator<T>.GetOnlineAverage(VectorSize);
            foreach(var vectorIndex in vectorIndices)
                aggregate.Add(_index.Storage[vectorIndex]);
            return aggregate.Span.ToArray();
        }

        /// <inheritdoc />
        public uint Size => _index.Storage.Size;
    }
}
