using System;
using CommunityToolkit.HighPerformance;

namespace BrightData.Types
{
    /// <summary>
    /// Read-only view over a binary vector - each bit represents an item in the vector
    /// </summary>
    /// <remarks>
    /// This is a view, not a copy: it observes the supplied data directly, so changes to the
    /// underlying storage are visible through the vector.
    /// </remarks>
    public readonly ref struct ReadOnlyBitVector : IBitVector
    {
        /// <summary>
        /// Creates a read-only bit vector over a data block
        /// </summary>
        /// <param name="data">Must contain at least enough words to represent <paramref name="size"/> bits</param>
        /// <param name="size">Number of logical bits in the vector</param>
        /// <exception cref="ArgumentException">Thrown when the data block is too small for the requested size</exception>
        public ReadOnlyBitVector(ReadOnlySpan<ulong> data, uint size)
        {
            if ((uint)data.Length < BitVector.GetRequiredSize(size))
                throw new ArgumentException($"Data must hold at least {BitVector.GetRequiredSize(size)} word(s) for a vector of size {size}.", nameof(data));
            Data = data;
            Size = size;
        }

        /// <summary>
        /// Underlying data
        /// </summary>
        public ReadOnlySpan<ulong> Data { get; } 

        /// <inheritdoc />
        public uint Size { get; }

        /// <inheritdoc />
        public bool this[int bitIndex]
        {
            get
            {
                if ((uint)bitIndex >= Size)
                    throw new ArgumentException("Bit index out of bounds", nameof(bitIndex));
                var mask = 1UL << bitIndex;
                var index = bitIndex / BitVector.NumBitsPerItem;
                return (Data[index] & mask) == mask;
            }
        }

        /// <inheritdoc />
        public ReadOnlySpan<ulong> AsSpan() => Data;

        /// <inheritdoc />
        public override string ToString() => BitVector.FormatBits(Size, Data);

        /// <inheritdoc />
        public ReadOnlySpan<byte> DataAsBytes => AsSpan().AsBytes();
    }
}
