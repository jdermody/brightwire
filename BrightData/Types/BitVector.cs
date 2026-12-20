using System;
using System.Text;
using System.Threading;
using CommunityToolkit.HighPerformance;

namespace BrightData.Types
{
    /// <summary>
    /// Binary vector - each bit represents an item in the vector
    /// </summary>
    /// <remarks>
    /// <para>
    /// Value semantics: a <see cref="BitVector"/> is a thin wrapper over shared
    /// <see cref="Memory{T}"/> storage, so copies of a vector observe the same underlying
    /// bits. Use the Clone extension method for an independent copy.
    /// </para>
    /// <para>
    /// Thread safety: the indexer setter and <see cref="SetBits"/> update words with
    /// compare-exchange loops, so concurrent writers targeting distinct bits are safe.
    /// Reads, <see cref="Clear"/>, and the in-place set operations are not synchronized.
    /// </para>
    /// </remarks>
    public readonly record struct BitVector : IBitVector
    {
        internal const int NumBitsPerItem = 64;

        /// <summary>
        /// Creates a fixed size bit vector from a data block
        /// </summary>
        /// <param name="data">Must contain at least enough words to represent <paramref name="size"/> bits</param>
        /// <param name="size"></param>
        /// <exception cref="ArgumentException">Thrown when the data block is too small for the requested size</exception>
        /// <remarks>
        /// The vector shares <paramref name="data"/>: mutations through this vector are visible in
        /// the caller's memory. Padding bits beyond <see cref="Size"/> in the final word are the
        /// caller's responsibility - word-level operations such as bit counting include them.
        /// </remarks>
        public BitVector(Memory<ulong> data, uint size)
        {
            if ((uint)data.Length < GetRequiredSize(size))
                throw new ArgumentException($"Data must hold at least {GetRequiredSize(size)} word(s) for a vector of size {size}.", nameof(data));
            Data = data;
            Size = size;
        }

        /// <summary>
        /// Creates a fixed size bit vector
        /// </summary>
        /// <param name="size"></param>
        public BitVector(uint size)
        {
            Data = new ulong[GetRequiredSize(size)];
            Size = size;
        }

        /// <summary>
        /// Creates a fixed size bit vector, copying the given data
        /// </summary>
        /// <param name="data">Must contain at least enough words to represent <paramref name="size"/> bits</param>
        /// <param name="size"></param>
        /// <exception cref="ArgumentException">Thrown when the data block is too small for the requested size</exception>
        /// <remarks>
        /// Padding bits beyond <see cref="Size"/> in the final word are cleared, so word-level
        /// operations never observe stale data.
        /// </remarks>
        public BitVector(ReadOnlySpan<ulong> data, uint size)
        {
            if ((uint)data.Length < GetRequiredSize(size))
                throw new ArgumentException($"Data must hold at least {GetRequiredSize(size)} word(s) for a vector of size {size}.", nameof(data));
            Data = data.ToArray();
            var padding = (int)(size % NumBitsPerItem);
            if (padding != 0)
                Data.Span[^1] &= (1UL << padding) - 1;
            Size = size;
        }

        /// <summary>
        /// Empty bit vector
        /// </summary>
        public static readonly BitVector Empty = new(0);

        internal static uint GetRequiredSize(uint size) => (uint)(size / NumBitsPerItem + (size % NumBitsPerItem > 0 ? 1 : 0));

        /// <summary>
        /// Underlying data
        /// </summary>
        public Memory<ulong> Data { get; }

        /// <inheritdoc />
        public uint Size { get; }

        /// <summary>
        /// Gets or sets an item in the vector
        /// </summary>
        /// <param name="bitIndex"></param>
        /// <exception cref="ArgumentException"></exception>
        public bool this[int bitIndex]
        {
            get
            {
                if ((uint)bitIndex >= Size)
                    throw new ArgumentException("Bit index out of bounds", nameof(bitIndex));
                var mask = 1UL << bitIndex;
                var index = bitIndex / NumBitsPerItem;
                return (Data.Span[index] & mask) == mask;
            }
            set
            {
                if ((uint)bitIndex >= Size)
                    throw new ArgumentException("Bit index out of bounds", nameof(bitIndex));
                var mask = 1UL << bitIndex;
                var index = bitIndex / NumBitsPerItem;

                var span = Data.Span;
                while (true) {
                    var previousValue = span[index];
                    var newValue = value 
                        ? previousValue | mask 
                        : previousValue & ~mask
                    ;
                    if (newValue == previousValue || Interlocked.CompareExchange(ref span[index], newValue, previousValue) == previousValue)
                        break;
                }
            }
        }

        /// <summary>
        /// Gets or sets an item in the vector
        /// </summary>
        /// <param name="bitIndex"></param>
        /// <exception cref="ArgumentException"></exception>
        public bool this[uint bitIndex]
        {
            get {
                if (bitIndex >= Size)
                    throw new ArgumentException("Bit index out of bounds", nameof(bitIndex));
                return this[(int)bitIndex];
            }
            set {
                if (bitIndex >= Size)
                    throw new ArgumentException("Bit index out of bounds", nameof(bitIndex));
                this[(int)bitIndex] = value;
            }
        }

        /// <summary>
        /// Sets a range of bits
        /// </summary>
        /// <param name="range"></param>
        /// <exception cref="ArgumentException">Thrown when the range falls outside the vector</exception>
        public void SetBits(Range range)
        {
            var size = (long)Size;
            var start = range.Start.IsFromEnd ? size - range.Start.Value : (long)range.Start.Value;
            var end = range.End.IsFromEnd ? size - range.End.Value : (long)range.End.Value;

            // Handle negative ranges properly
            if (start < 0 || end < 0 || end < start || start >= size || end > size)
                throw new ArgumentException("Invalid range", nameof(range));

            if (end == start)
                return;

            var span = Data.Span;
            var firstWord = (int)(start / NumBitsPerItem);
            var lastWord = (int)((end - 1) / NumBitsPerItem);
            for (var word = firstWord; word <= lastWord; word++) {
                var wordStart = (long)word * NumBitsPerItem;
                var lo = (int)(Math.Max(start, wordStart) - wordStart);
                var hi = (int)(Math.Min(end, wordStart + NumBitsPerItem) - wordStart);
                // Full-word ranges shift by 64, which C# masks to a no-op, so special-case them.
                var mask = hi - lo == NumBitsPerItem ? ulong.MaxValue : ((1UL << (hi - lo)) - 1) << lo;
                while (true) {
                    var previousValue = span[word];
                    var newValue = previousValue | mask;
                    if (newValue == previousValue || Interlocked.CompareExchange(ref span[word], newValue, previousValue) == previousValue)
                        break;
                }
            }
        }

        /// <summary>
        /// Clears all bits
        /// </summary>
        public void Clear() => Data.Span.Clear();

        /// <summary>
        /// Underlying data
        /// </summary>
        /// <returns></returns>
        public ReadOnlySpan<ulong> AsSpan() => Data.Span;

        /// <summary>
        /// Xors this vector's bits with another vector's bits, in place
        /// </summary>
        /// <param name="other">Must have the same word count as this vector</param>
        /// <exception cref="ArgumentException">Thrown when the two vectors have different word counts</exception>
        public void XorInPlace(in BitVector other) => ExtensionMethods.Xor(Data.Span, other.AsSpan());

        /// <summary>
        /// Computes the bitwise union (OR) of this vector and another vector, in place
        /// </summary>
        /// <param name="other">Must have the same word count as this vector</param>
        /// <exception cref="ArgumentException">Thrown when the two vectors have different word counts</exception>
        public void UnionInPlace(in BitVector other) => ExtensionMethods.Or<ulong>(Data.Span, other.AsSpan());

        /// <summary>
        /// Computes the bitwise intersection (AND) of this vector and another vector, in place
        /// </summary>
        /// <param name="other">Must have the same word count as this vector</param>
        /// <exception cref="ArgumentException">Thrown when the two vectors have different word counts</exception>
        public void IntersectionInPlace(in BitVector other) => ExtensionMethods.And<ulong>(Data.Span, other.AsSpan());

        /// <inheritdoc />
        public override string ToString() => FormatBits(Size, Data.Span);

        /// <summary>
        /// Formats the leading bits of a vector as a string of '1' and '0' characters,
        /// truncating at 128 bits with a trailing ellipsis.
        /// </summary>
        /// <param name="size">Number of logical bits in the vector</param>
        /// <param name="data">Backing words; must be large enough to represent <paramref name="size"/> bits</param>
        internal static string FormatBits(uint size, ReadOnlySpan<ulong> data)
        {
            var sb = new StringBuilder();
            var limit = (int)Math.Min(size, 128);
            for (var i = 0; i < limit; i++)
                sb.Append(((data[i / NumBitsPerItem] >> (i % NumBitsPerItem)) & 1) != 0 ? '1' : '0');
            if (size > 128)
                sb.Append("...");
            return sb.ToString();
        }

        /// <inheritdoc />
        public ReadOnlySpan<byte> DataAsBytes => AsSpan().AsBytes();
    }
}
