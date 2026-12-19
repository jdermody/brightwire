using System;
using System.Buffers;

namespace BrightData.Buffer
{
    /// <summary>
    /// Adapts appendable buffers to buffer writers.
    /// Spans are handed out from the start of the staging buffer: because the target buffer copies
    /// every appended item, the staging area is recycled after each fully-consumed span, keeping
    /// memory bounded by the largest size hint requested rather than the total volume written.
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="buffer"></param>
    /// <param name="defaultBufferSize"></param>
    internal class BlockBufferWriter<T>(IAppendBlocks<T> buffer, int defaultBufferSize = 256) : IBufferWriter<T>
        where T : notnull
    {
        int _pos;            // items committed from the currently handed-out span
        int _spanLength;     // length of the currently handed-out span (0 when no span is open)
        T[] _tempBuffer = new T[Math.Max(1, defaultBufferSize)];

        public void Advance(int count)
        {
            if ((uint)count > (uint)(_spanLength - _pos))
                throw new ArgumentOutOfRangeException(nameof(count), $"Cannot advance by {count} - only {_spanLength - _pos} uncommitted items remain in the current span");

            if (count > 0)
                buffer.Append(_tempBuffer.AsSpan(_pos, count));

            _pos += count;

            if (_pos == _spanLength)
            {
                // Span fully consumed - committed data has been copied into the target buffer, so recycle the staging area
                _pos = 0;
                _spanLength = 0;
            }
        }

        public Memory<T> GetMemory(int sizeHint = 0)
        {
            var size = EnsureSpan(sizeHint);
            return new Memory<T>(_tempBuffer, 0, size);
        }

        public Span<T> GetSpan(int sizeHint = 0)
        {
            var size = EnsureSpan(sizeHint);
            return _tempBuffer.AsSpan(0, size);
        }

        public int Capacity => _tempBuffer.Length - _pos;

        int EnsureSpan(int sizeHint)
        {
            var size = Math.Max(1, sizeHint);
            if (_tempBuffer.Length < size)
                Array.Resize(ref _tempBuffer, Math.Max(size, _tempBuffer.Length * 2));

            // Any prior span is superseded; uncommitted writes to it are discarded per the IBufferWriter contract
            _pos = 0;
            _spanLength = size;
            return size;
        }
    }
}
