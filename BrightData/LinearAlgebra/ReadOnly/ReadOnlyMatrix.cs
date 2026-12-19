using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using BrightData.LinearAlgebra.Segments;
using CommunityToolkit.HighPerformance;
using CommunityToolkit.HighPerformance.Buffers;

namespace BrightData.LinearAlgebra.ReadOnly
{
    /// <summary>
    /// Read only matrix
    /// </summary>
    public class ReadOnlyMatrix<T> : ReadOnlyTensorBase<T, IReadOnlyMatrix<T>>, IReadOnlyMatrix<T>, IEquatable<ReadOnlyMatrix<T>>
        where T: unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        const int HeaderSize = 8;
        readonly ReadOnlyTensorValueSemantics<T, ReadOnlyMatrix<T>> _valueSemantics;
        static readonly Func<ReadOnlyMatrix<T>, (uint, uint, uint, uint)> ShapeKey = m => (m.RowCount, m.ColumnCount, 0u, 0u);

        ReadOnlyMatrix(ReadOnlyMemory<T> data) : base(new ReadOnlyTensorSegment<T>(data))
        {
            _valueSemantics = new(this, ShapeKey);
        }

        /// <summary>
        /// Creates a matrix from bytes in the byte span serialisation format:
        /// [uint: column count][uint: row count][bytes: raw values] (produced by <see cref="DataAsBytes"/>)
        /// </summary>
        /// <param name="data">Byte span containing the header followed by the matrix values</param>
        public ReadOnlyMatrix(ReadOnlySpan<byte> data) : this(data[HeaderSize..].Cast<byte, T>().ToArray())
        {
            ColumnCount = BinaryPrimitives.ReadUInt32LittleEndian(data);
            RowCount = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
            if (ColumnCount * RowCount != ReadOnlySegment.Size)
                throw new ArgumentException($"Expected rows ({RowCount}) * columns ({ColumnCount}) to equal input size ({ReadOnlySegment.Size})");
        }

        /// <summary>
        /// Creates a matrix from float memory
        /// </summary>
        /// <param name="data"></param>
        /// <param name="rows"></param>
        /// <param name="columns"></param>
        public ReadOnlyMatrix(ReadOnlyMemory<T> data, uint rows, uint columns) : this(data)
        {
            RowCount = rows;
            ColumnCount = columns;
            if (ColumnCount * RowCount != ReadOnlySegment.Size)
                throw new ArgumentException($"Expected rows ({RowCount}) * columns ({ColumnCount}) to equal input size ({ReadOnlySegment.Size})");
        }

        /// <summary>
        /// Creates an empty matrix
        /// </summary>
        /// <param name="rows"></param>
        /// <param name="columns"></param>
        public ReadOnlyMatrix(uint rows, uint columns) : this(new T[rows * columns], rows, columns)
        {
        }

        /// <summary>
        /// Creates a matrix from the initializer
        /// </summary>
        /// <param name="rows"></param>
        /// <param name="columns"></param>
        /// <param name="initializer">Callback that receives the row and column index of each value</param>
        public ReadOnlyMatrix(uint rows, uint columns, Func<uint, uint, T> initializer) : this(ReadOnlyMemory<T>.Empty)
        {
            RowCount = rows;
            ColumnCount = columns;
            var data = new T[rows * columns];
            var ptr = data.AsSpan();
            for (uint i = 0, len = (uint)ptr.Length; i < len; i++)
                ptr[(int)i] = initializer(i % rows, i / rows);
            ReadOnlySegment = new ReadOnlyTensorSegment<T>(data);
        }

        /// <summary>
        /// Creates a matrix from a segment
        /// </summary>
        /// <param name="segment">Segment containing the matrix values</param>
        /// <param name="rowCount">Number of rows</param>
        /// <param name="columnCount">Number of columns</param>
        /// <exception cref="ArgumentException">Thrown when rows * columns does not equal the segment size</exception>
        public ReadOnlyMatrix(IReadOnlyNumericSegment<T> segment, uint rowCount, uint columnCount) : base(segment)
        {
            RowCount = rowCount;
            ColumnCount = columnCount;
            _valueSemantics = new(this, ShapeKey);
            if (ColumnCount * RowCount != ReadOnlySegment.Size)
                throw new ArgumentException($"Expected rows ({RowCount}) * columns ({ColumnCount}) to equal input size ({ReadOnlySegment.Size})");
        }

        /// <inheritdoc />
        public override void WriteTo(BinaryWriter writer)
        {
            writer.Write(2);
            writer.Write(ColumnCount);
            writer.Write(RowCount);
            writer.Write(ReadOnlySegment);
        }

        /// <inheritdoc />
        public override void Initialize(BrightDataContext context, BinaryReader reader)
        {
            var size = reader.ReadInt32();
            if (size != 2)
                throw new ArgumentException("Unexpected array size");
            ColumnCount = reader.ReadUInt32();
            RowCount = reader.ReadUInt32();
            ReadOnlySegment = new ReadOnlyTensorSegment<T>(reader.BaseStream.ReadArray<T>(ColumnCount * RowCount));
            Unsafe.AsRef(in _valueSemantics) = new(this, ShapeKey);
        }

        /// <inheritdoc />
        public uint RowCount { get; private set; }

        /// <inheritdoc />
        public uint ColumnCount { get; private set; }

        /// <inheritdoc />
        public T this[int rowY, int columnX] => ReadOnlySegment[(int)(columnX * RowCount + rowY)];

        /// <inheritdoc />
        public T this[uint rowY, uint columnX] => ReadOnlySegment[columnX * RowCount + rowY];

        /// <inheritdoc />
        public IMatrix<T> Create(LinearAlgebraProvider<T> lap) => lap.CreateMatrix(RowCount, ColumnCount, ReadOnlySegment);

        /// <inheritdoc />
        public IReadOnlyMatrix<T> Transpose()
        {
            var (segment, rowCount, columnCount) = ReadOnlySegment.Transpose(RowCount, ColumnCount);
            return new ReadOnlyMatrix<T>(segment, rowCount, columnCount);
        }

        /// <inheritdoc />
        public IReadOnlyNumericSegment<T> GetReadOnlyRow(uint index) => new ReadOnlyTensorSegmentWrapper<T>(ReadOnlySegment, index, RowCount, ColumnCount);

        /// <inheritdoc />
        public IReadOnlyNumericSegment<T> GetReadOnlyColumn(uint index) => new ReadOnlyTensorSegmentWrapper<T>(ReadOnlySegment, index * RowCount, 1, RowCount);

        /// <inheritdoc />
        public ReadOnlySpan<T> GetColumnSpan(uint columnX)
        {
            if (ReadOnlySegment.Contiguous is not null) {
                var ret = ReadOnlySegment.Contiguous.ReadOnlySpan;
                return ret.Slice((int)(columnX * RowCount), (int)RowCount);
            }
            using var column = GetReadOnlyColumn(columnX);
            return column.ToNewArray();
        }

        /// <inheritdoc />
        public ReadOnlySpan<T> GetRowSpan(uint rowY, ref SpanOwner<T> temp) => GetReadOnlyRow(rowY).GetSpan(ref temp, out var _);

        /// <inheritdoc />
        public override bool Equals(object? obj) => _valueSemantics.Equals(obj as ReadOnlyMatrix<T>);

        /// <inheritdoc />
        public bool Equals(ReadOnlyMatrix<T>? other) => _valueSemantics.Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() => _valueSemantics.GetHashCode();

        /// <inheritdoc />
        public override string ToString() => $"Read Only Matrix (Rows: {RowCount}, Columns: {ColumnCount}) {CreateValuePreview()}";

        /// <inheritdoc />
        public override ReadOnlySpan<byte> DataAsBytes => GetDataAsBytes(ReadOnlySegment, RowCount, ColumnCount);

        internal static ReadOnlySpan<byte> GetDataAsBytes(IReadOnlyNumericSegment<T> segment, uint rowCount, uint columnCount)
            => CreateDataWithHeader(segment, columnCount, rowCount);

        /// <inheritdoc />
        protected override ReadOnlyMatrix<T> Create(MemoryOwner<T> memory)
        {
            try {
                return new ReadOnlyMatrix<T>(memory.Span.ToArray(), RowCount, ColumnCount);
            }
            finally {
                memory.Dispose();
            }
        }
    }
}
