using System;
using System.Buffers;
using System.Threading.Tasks;

namespace BrightData.Buffer.ByteBlockReaders
{
    /// <summary>
    /// Reads from memory.
    /// Updates may extend the underlying buffer, matching file-backed reader behavior.
    /// </summary>
    internal class MemoryByteBlockReader : IByteBlockReader
    {
        readonly object _lock = new();
        readonly IMemoryOwner<byte>? _owner;
        readonly IDisposable? _disposable;

        Memory<byte> _memory;
        uint _size;

        /// <summary>
        /// Creates a memory backed reader
        /// </summary>
        /// <param name="memory">Initial writable view of the underlying buffer</param>
        /// <param name="disposable">Optional resource to dispose with the reader</param>
        public MemoryByteBlockReader(Memory<byte> memory, IDisposable? disposable = null)
        {
            _memory = memory;
            _disposable = disposable;
            _size = (uint)memory.Length;
        }

        /// <summary>
        /// Creates a memory backed reader from an owned memory buffer
        /// </summary>
        /// <param name="owner">Owner of the underlying buffer</param>
        public MemoryByteBlockReader(IMemoryOwner<byte> owner)
            : this(owner.Memory)
        {
            _owner = owner;
        }

        /// <inheritdoc />
        public uint Size => _size;

        /// <inheritdoc />
        public void Dispose()
        {
            lock (_lock)
            {
                _owner?.Dispose();
                _disposable?.Dispose();
            }
        }

        /// <inheritdoc />
        public Task<ReadOnlyMemory<byte>> GetBlock(uint offset, uint numBytes)
        {
            if (numBytes == 0)
                return Task.FromResult(ReadOnlyMemory<byte>.Empty);

            Memory<byte> memory;
            lock (_lock)
                memory = _memory;

            return Task.FromResult<ReadOnlyMemory<byte>>(memory.Slice((int)offset, (int)numBytes));
        }

        /// <inheritdoc />
        public Task Update(uint byteOffset, ReadOnlyMemory<byte> data)
        {
            lock (_lock)
            {
                long offset = byteOffset;
                long length = data.Length;
                long newLength = offset + length;

                if (newLength < 0 || newLength > uint.MaxValue)
                    throw new OverflowException($"Updated memory length {newLength} exceeds the supported uint byte range");

                if (newLength > _size)
                {
                    var expanded = new byte[newLength];

                    // Copy the existing contents into the expanded buffer. Any gap between the
                    // previous end and byteOffset remains zero-filled, matching file extension.
                    _memory.CopyTo(expanded);
                    data.Span.CopyTo(expanded.AsSpan((int)offset));

                    _memory = expanded;
                    _size = (uint)newLength;
                }
                else
                {
                    data.Span.CopyTo(_memory.Span[(int)offset..]);
                }
            }

            return Task.CompletedTask;
        }
    }
}
