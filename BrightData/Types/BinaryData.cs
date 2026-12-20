using System;
using System.Buffers.Binary;
using System.Collections;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace BrightData.Types
{
    /// <summary>
    /// Blob of binary data
    /// </summary>
    /// <remarks>
    /// The default value of this struct is treated as empty binary data. Note that the
    /// <see cref="BinaryData(byte[])"/> constructor does not copy the supplied array - callers
    /// must not mutate arrays after constructing a <see cref="BinaryData"/> from them.
    /// </remarks>
    public readonly struct BinaryData :
        ICanWriteToBinaryWriter,
        ICanInitializeFromBinaryReader,
        IEquatable<BinaryData>,
        IHaveDataAsReadOnlyByteSpan,
        IHaveSize,
        IHaveReadOnlyContiguousMemory<byte>,
        IHaveMemory<byte>
    {
        readonly byte[] _data;

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="data">Binary data blob - note that the array is not copied and must not be
        /// mutated by the caller after construction</param>
        public BinaryData(params byte[] data) => _data = data;

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="memory"></param>
        public BinaryData(ReadOnlyMemory<byte> memory)
        {
            if (MemoryMarshal.TryGetArray(memory, out var segment) && segment.Offset == 0)
                _data = segment.Array!;
            else
                _data = memory.ToArray();
        }

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="data">Binary data blob</param>
        public BinaryData(ReadOnlySpan<byte> data) => _data = data.ToArray();

        /// <summary>
        /// Returns the data as a span
        /// </summary>
        public ReadOnlySpan<byte> Data => _data is null ? ReadOnlySpan<byte>.Empty : _data.AsSpan();

        /// <summary>
        /// Empty binary data
        /// </summary>
        public static readonly BinaryData Empty = new([]);

        /// <inheritdoc />
        public void Initialize(BrightDataContext context, BinaryReader reader)
        {
            var size = reader.ReadInt32();
            if (size < 0)
                throw new InvalidDataException($"Invalid BinaryData size: {size}");
            // This is a readonly struct, but the serialisation pattern requires mutating the
            // field in place (the struct is deserialised into a local and then assigned), so
            // we take a reference to the field. Callers must not copy the struct between
            // deserialisation and use, or the mutation may be lost.
            ref var array = ref Unsafe.AsRef(in _data);
            array = reader.BaseStream.ReadArray<byte>((uint)size);
        }

        /// <inheritdoc />
        public void WriteTo(BinaryWriter writer)
        {
            writer.Write(Data.Length);
            writer.Write(Data);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            var hex = Convert.ToHexString(SHA512.HashData(Data));

            var sb = new StringBuilder(hex.Length + (hex.Length >> 3) + 1);
            for (var i = 0; i < hex.Length; i += 2)
            {
                sb.Append(hex, i, 2);
                if (i % 8 == 6)
                    sb.Append(' ');
            }

            var hash = sb.ToString();
            return $"Hash:{hash}, Size:{Data.Length:N0}";
        }

        /// <inheritdoc />
        public bool Equals(BinaryData other) => Data.SequenceEqual(other.Data);

        /// <inheritdoc />
        public override bool Equals(object? obj) => obj is BinaryData other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode()
        {
            var hashCode = new HashCode();
            var data = Data;
            var offset = 0;
            for (; offset + 8 <= data.Length; offset += 8)
                hashCode.Add(BinaryPrimitives.ReadInt64LittleEndian(data[offset..]));
            if (offset < data.Length)
            {
                Span<byte> tail = stackalloc byte[8];
                data[offset..].CopyTo(tail);
                hashCode.Add(BinaryPrimitives.ReadInt64LittleEndian(tail));
            }
            hashCode.Add(data.Length);
            return hashCode.ToHashCode();
        }

        /// <summary>
        /// Binary data equality
        /// </summary>
        /// <param name="obj1"></param>
        /// <param name="obj2"></param>
        /// <returns></returns>
        public static bool operator ==(BinaryData obj1, BinaryData obj2) => obj1.Equals(obj2);

        /// <summary>
        /// Binary data non equality
        /// </summary>
        /// <param name="obj1"></param>
        /// <param name="obj2"></param>
        /// <returns></returns>
        public static bool operator !=(BinaryData obj1, BinaryData obj2) => !obj1.Equals(obj2);

        /// <inheritdoc />
        public ReadOnlySpan<byte> DataAsBytes => Data;

        /// <inheritdoc />
        public uint Size => (uint)Data.Length;

        /// <inheritdoc />
        public ReadOnlySpan<byte> ReadOnlySpan => Data;

        /// <inheritdoc />
        public ReadOnlyMemory<byte> ContiguousMemory => _data ?? [];

        /// <inheritdoc />
        public ReadOnlyMemory<byte> ReadOnlyMemory => _data ?? [];
    }
}
