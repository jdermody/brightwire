using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using BrightData.Types;
using CommunityToolkit.HighPerformance;

namespace BrightData.Buffer.ReadOnly
{
    /// <summary>
    /// Read only buffer that reads from a section of a byte block reader
    /// </summary>
    /// <typeparam name="T"></typeparam>
    internal class BlockReaderReadOnlyBuffer<T> : TypedBufferBase<T>, IReadOnlyBufferWithMetaData<T> where T : unmanaged
    {
        readonly IByteBlockReader _reader;
        readonly uint _offset, _byteSize, _sizeOfT;
        // Guards the single-entry last-block cache below. GetTypedBlock is called
        // concurrently (CopyRows fans block reads out with Task.WhenAll, and two
        // workers sharing one IDataTable hit the same buffer instance), so the
        // check / read / store sequence must be atomic: without this lock a thread
        // could observe _lastBlockIndex == its index while _lastBlock already held
        // a different block's memory, silently returning the wrong block's data.
        readonly Lock _cacheLock = new();
        ReadOnlyMemory<T>? _lastBlock = null;
        uint _lastBlockIndex = uint.MaxValue;

        public BlockReaderReadOnlyBuffer(IByteBlockReader reader, MetaData metadata, uint offset, uint byteSize, uint blockSize)
        {
            if (byteSize == 0)
                throw new ArgumentException("Byte size must be greater than zero", nameof(byteSize));
            if (blockSize == 0)
                throw new ArgumentException("Block size must be greater than zero", nameof(blockSize));

            MetaData = metadata;
            _reader = reader;
            _offset = offset;
            _byteSize = byteSize;
            _sizeOfT = (uint)Unsafe.SizeOf<T>();
            BlockSize = Math.Min(blockSize, byteSize / (uint)Unsafe.SizeOf<T>());
            var denominator = _sizeOfT * BlockSize;
            BlockCount = byteSize / denominator + (byteSize % denominator == 0 ? 0u : 1u);
        }

        public uint BlockSize { get; }
        public uint BlockCount { get; }
        public Type DataType => typeof(T);
        public uint Size => _byteSize / _sizeOfT;

        public async Task ForEachBlock(BlockCallback<T> callback, CancellationToken ct = default)
        {
            for (uint i = 0; i < BlockCount && !ct.IsCancellationRequested; i++) {
                var block = await GetTypedBlock(i);
                callback(block.Span);
            }
        }

        public uint[] BlockSizes
        {
            get
            {
                var ret = new uint[BlockCount];
                var lastBlockIndex = BlockCount - 1;
                for (uint i = 0; i < lastBlockIndex; i++)
                    ret[i] = BlockSize;
                
                var start = _offset + lastBlockIndex * BlockSize * _sizeOfT;
                var end = Math.Min(start + BlockSize * _sizeOfT, _byteSize + _offset);
                ret[lastBlockIndex] = (end - start) / _sizeOfT;
                return ret;
            }
        }

        public override async Task<ReadOnlyMemory<T>> GetTypedBlock(uint blockIndex)
        {
            if (blockIndex >= BlockCount)
                throw new ArgumentOutOfRangeException(nameof(blockIndex), $"Block index {blockIndex} exceeds total block count {BlockCount}");
            lock (_cacheLock) {
                if (_lastBlockIndex == blockIndex && _lastBlock.HasValue)
                    return _lastBlock.Value;
            }

            var start = _offset + blockIndex * BlockSize * _sizeOfT;
            var end = Math.Min(start + BlockSize * _sizeOfT, _byteSize + _offset);
            var byteBlock = await _reader.GetBlock(start, end - start);
            var ret = byteBlock.Cast<byte, T>();
            lock (_cacheLock) {
                _lastBlockIndex = blockIndex;
                _lastBlock = ret;
            }
            return ret;
        }

        public override async IAsyncEnumerable<T> EnumerateAllTyped()
        {
            for (uint i = 0; i < BlockCount; i++) {
                var block = await GetTypedBlock(i);
                for (var j = 0; j < block.Length; j++)
                    yield return block.Span[j];
            }
        }

        public MetaData MetaData { get; }
    }
}
