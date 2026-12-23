using System;
using System.Buffers;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace BrightData.LinearAlgebra.VectorIndexing.Storage
{
    /// <summary>
    /// In-memory vector storage backed by a pooled array that grows as vectors are added.
    /// </summary>
    /// <remarks>
    /// The spans returned by the indexer and <see cref="Get"/> view the internal buffer directly:
    /// they are invalidated by any later <see cref="Add"/> that grows the buffer (and by
    /// <see cref="Dispose"/>). Callers must copy the data if they need it to survive further additions.
    /// </remarks>
    internal class InMemoryVectorStorage<T> : IStoreVectors<T>
        where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        const int DefaultInitialCapacity = 16;

        T[] _buffer;
        int _writtenCount;
        readonly Lock _writeLock = new();
        int _disposedFlag;

        public InMemoryVectorStorage(uint vectorSize, uint? capacity)
        {
            if (vectorSize == 0)
                throw new ArgumentOutOfRangeException(nameof(vectorSize), "Vector size must be greater than zero.");
            VectorSize = vectorSize;

            long initialCapacity = capacity.HasValue
                ? (long)capacity.Value * vectorSize
                : DefaultInitialCapacity;
            if (initialCapacity < vectorSize)
                initialCapacity = vectorSize;
            if (initialCapacity > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(capacity), "Requested capacity is too large.");

            _buffer = ArrayPool<T>.Shared.Rent((int)initialCapacity);
        }

        public void Dispose()
        {
            // Interlocked so concurrent Dispose() calls cannot return the same pooled
            // array to ArrayPool.Shared twice (which would hand one live array to two
            // storages and silently corrupt the other one's data).
            if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
                return;

            // Zero the written region so lingering spans cannot observe stale data, then
            // return the buffer to the pool for immediate reuse instead of waiting for
            // the garbage collector. (Spans obtained before a buffer growth were already
            // invalidated by the grow - see the class remarks.)
            Array.Clear(_buffer, 0, _writtenCount);
            ArrayPool<T>.Shared.Return(_buffer);
            _buffer = Array.Empty<T>();
            _writtenCount = 0;
        }

        public VectorStorageType StorageType => VectorStorageType.InMemory;
        public uint VectorSize { get; }
        public uint Size => (uint)(_writtenCount / VectorSize);
        public ReadOnlySpan<T> this[uint index]
        {
            get
            {
                ThrowIfDisposed();
                var offset = (long)index * VectorSize;
                if (offset + VectorSize > _writtenCount)
                    throw new ArgumentOutOfRangeException(nameof(index), $"Vector index {index} is out of range (size {Size}).");
                return _buffer.AsSpan((int)offset, (int)VectorSize);
            }
        }

        public ReadOnlyMemory<T> Get(uint index)
        {
            ThrowIfDisposed();
            var offset = (long)index * VectorSize;
            if (offset + VectorSize > _writtenCount)
                throw new ArgumentOutOfRangeException(nameof(index), $"Vector index {index} is out of range (size {Size}).");
            return _buffer.AsMemory((int)offset, (int)VectorSize);
        }

        public uint Add(ReadOnlySpan<T> vector)
        {
            ThrowIfDisposed();
            if (vector.Length != VectorSize)
                throw new ArgumentException($"Expected vector to be size {VectorSize} but received {vector.Length}", nameof(vector));

            lock (_writeLock)
            {
                var index = (uint)(_writtenCount / VectorSize);
                var required = _writtenCount + vector.Length;
                if (required > _buffer.Length)
                    Grow(required);
                vector.CopyTo(_buffer.AsSpan(_writtenCount, vector.Length));
                _writtenCount = required;
                return index;
            }
        }

        void Grow(int required)
        {
            long newCapacity = Math.Max((long)_buffer.Length * 2, required);
            if (newCapacity > int.MaxValue)
                throw new OutOfMemoryException($"Cannot grow vector storage beyond {int.MaxValue} elements.");
            var newBuffer = ArrayPool<T>.Shared.Rent((int)newCapacity);
            Array.Copy(_buffer, newBuffer, _writtenCount);
            ArrayPool<T>.Shared.Return(_buffer);
            _buffer = newBuffer;
        }

        public void ForEach(IndexedSpanCallbackWithVectorIndex<T> callback, CancellationToken ct)
        {
            ThrowIfDisposed();
            if (Size < Consts.MinimumSizeForParallel)
            {
                for (uint i = 0U, size = Size; i < size && !ct.IsCancellationRequested; i++)
                    callback(this[i], i);
            }
            else
            {
                Parallel.For(0, Size, new ParallelOptions { CancellationToken = ct }, i => callback(this[(uint)i], (uint)i));
            }
        }

        public unsafe void ForEach(ReadOnlySpan<uint> indices, IndexedSpanCallbackWithVectorIndexAndRelativeIndex<T> callback)
        {
            ThrowIfDisposed();
            var len = indices.Length;
            if (len < Consts.MinimumSizeForParallel)
            {
                for (var i = 0U; i < len; i++)
                {
                    var vectorIndex = indices[(int)i];
                    callback(this[vectorIndex], vectorIndex, i);
                }
            }
            else
            {
                fixed (uint* indexPtr = indices)
                {
                    var index = indexPtr;
                    Parallel.For(0, len, i =>
                    {
                        var vectorIndex = index[i];
                        callback(this[vectorIndex], vectorIndex, (uint)i);
                    });
                }
            }
        }

        public ReadOnlyMemory<T>[] GetAll()
        {
            ThrowIfDisposed();
            var size = Size;
            var ret = new ReadOnlyMemory<T>[size];
            for (var i = 0U; i < size; i++)
                ret[i] = Get(i);
            return ret;
        }

        private void ThrowIfDisposed()
        {
            if (Volatile.Read(ref _disposedFlag) != 0)
                throw new ObjectDisposedException(nameof(InMemoryVectorStorage<T>));
        }
    }
}
