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
    /// Read only tensor
    /// </summary>
    public class ReadOnlyTensor3D<T> : ReadOnlyTensorBase<T, IReadOnlyTensor3D<T>>, IReadOnlyTensor3D<T>, IEquatable<ReadOnlyTensor3D<T>>
        where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        const int HeaderSize = 12;
        readonly ReadOnlyTensorValueSemantics<T, ReadOnlyTensor3D<T>> _valueSemantics;
        static readonly Func<ReadOnlyTensor3D<T>, (uint, uint, uint, uint)> ShapeKey = t => (t.RowCount, t.ColumnCount, t.Depth, 0u);

        /// <summary>
        /// Creates a tensor from matrices
        /// </summary>
        /// <param name="matrices">Matrices to stack into this tensor - all must have the same dimensions</param>
        /// <exception cref="ArgumentException">Thrown when no matrices are supplied or when matrices have differing dimensions</exception>
        public ReadOnlyTensor3D(IReadOnlyMatrix<T>[] matrices) : base(new ReadOnlyTensorSegment<T>(ReadOnlyMemory<T>.Empty))
        {
            if (matrices.Length == 0)
                throw new ArgumentException("At least one matrix is required", nameof(matrices));
            Depth = (uint)matrices.Length;
            var firstMatrix = matrices[0];
            RowCount = firstMatrix.RowCount;
            ColumnCount = firstMatrix.ColumnCount;
            
            var data = new T[MatrixSize * Depth];
            var ptr = data.AsSpan();
            uint offset = 0;
            foreach (var matrix in matrices) {
                if (matrix.RowCount != RowCount || matrix.ColumnCount != ColumnCount)
                    throw new ArgumentException($"Expected all matrices to have {RowCount} rows and {ColumnCount} columns", nameof(matrices));
                var temp = SpanOwner<T>.Empty;
                var span = matrix.GetSpan(ref temp, out var wasTempUsed);
                try {
                    span.CopyTo(ptr.Slice((int)offset, (int)MatrixSize));
                }
                finally {
                    if (wasTempUsed)
                        temp.Dispose();
                }
                offset += MatrixSize;
            }
            ReadOnlySegment = new ReadOnlyTensorSegment<T>(data);
            _valueSemantics = new(this, ShapeKey);
        }

        /// <summary>
        /// Creates a tensor from a segment
        /// </summary>
        /// <param name="segment">Segment containing the tensor values</param>
        /// <param name="depth">Number of matrices</param>
        /// <param name="rowCount">Number of rows</param>
        /// <param name="columnCount">Number of columns</param>
        /// <exception cref="ArgumentException">Thrown when matrix size * depth does not equal the segment size</exception>
        public ReadOnlyTensor3D(IReadOnlyNumericSegment<T> segment, uint depth, uint rowCount, uint columnCount) : base(segment)
        {
            Depth = depth;
            RowCount = rowCount;
            ColumnCount = columnCount;
            _valueSemantics = new(this, ShapeKey);
            if (MatrixSize * Depth != ReadOnlySegment.Size)
                throw new ArgumentException($"Expected matrix size ({MatrixSize}) * depth ({Depth}) to equal input size ({ReadOnlySegment.Size})");
        }

        /// <summary>
        /// Creates a tensor from bytes in the byte span serialisation format:
        /// [uint: column count][uint: row count][uint: depth][bytes: raw values] (produced by <see cref="DataAsBytes"/>)
        /// </summary>
        /// <param name="data">Byte span containing the header followed by the tensor values</param>
        public ReadOnlyTensor3D(ReadOnlySpan<byte> data) : base(new ReadOnlyTensorSegment<T>(data[HeaderSize..].Cast<byte, T>().ToArray()))
        {
            ColumnCount = BinaryPrimitives.ReadUInt32LittleEndian(data);
            RowCount = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
            Depth = BinaryPrimitives.ReadUInt32LittleEndian(data[8..]);
            _valueSemantics = new(this, ShapeKey);
            if (MatrixSize * Depth != ReadOnlySegment.Size)
                throw new ArgumentException($"Expected matrix size ({MatrixSize}) * depth ({Depth}) to equal input size ({ReadOnlySegment.Size})");
        }

        /// <summary>
        /// Creates a tensor from memory
        /// </summary>
        /// <param name="data"></param>
        /// <param name="depth"></param>
        /// <param name="rowCount"></param>
        /// <param name="columnCount"></param>
        public ReadOnlyTensor3D(ReadOnlyMemory<T> data, uint depth, uint rowCount, uint columnCount) : base(new ReadOnlyTensorSegment<T>(data))
        {
            Depth = depth;
            RowCount = rowCount;
            ColumnCount = columnCount;
            _valueSemantics = new(this, ShapeKey);
            if (MatrixSize * Depth != ReadOnlySegment.Size)
                throw new ArgumentException($"Expected matrix size ({MatrixSize}) * depth ({Depth}) to equal input size ({ReadOnlySegment.Size})");
        }

        /// <inheritdoc />
        public override void WriteTo(BinaryWriter writer)
        {
            writer.Write(3);
            writer.Write(ColumnCount);
            writer.Write(RowCount);
            writer.Write(Depth);
            writer.Write(ReadOnlySegment);
        }

        /// <inheritdoc />
        public override void Initialize(BrightDataContext context, BinaryReader reader)
        {
            if (reader.ReadInt32() != 3)
                throw new ArgumentException("Unexpected array size");

            ColumnCount = reader.ReadUInt32();
            RowCount = reader.ReadUInt32();
            Depth = reader.ReadUInt32();
            ReadOnlySegment = new ReadOnlyTensorSegment<T>(reader.BaseStream.ReadArray<T>(ColumnCount * RowCount * Depth));
            Unsafe.AsRef(in _valueSemantics) = new(this, ShapeKey);
        }

        /// <inheritdoc />
        public uint Depth { get; private set; }

        /// <inheritdoc />
        public uint RowCount { get; private set; }

        /// <inheritdoc />
        public uint ColumnCount { get; private set; }

        /// <inheritdoc />
        public uint MatrixSize => RowCount * ColumnCount;

        /// <inheritdoc />
        public T this[int depth, int rowY, int columnX] => ReadOnlySegment[depth * MatrixSize + columnX * RowCount + rowY];

        /// <inheritdoc />
        public T this[uint depth, uint rowY, uint columnX] => ReadOnlySegment[depth * MatrixSize + columnX * RowCount + rowY];

        /// <inheritdoc />
        public ITensor3D<T> Create(LinearAlgebraProvider<T> lap) => lap.CreateTensor3D(this);

        /// <inheritdoc />
        public IReadOnlyMatrix<T> GetMatrix(uint index)
        {
            var segment = new ReadOnlyTensorSegmentWrapper<T>(ReadOnlySegment, index * MatrixSize, 1, MatrixSize);
            return new ReadOnlyMatrix<T>(segment, RowCount, ColumnCount);
        }

        /// <inheritdoc />
        public override bool Equals(object? obj) => _valueSemantics.Equals(obj as ReadOnlyTensor3D<T>);

        /// <inheritdoc />
        public override int GetHashCode() => _valueSemantics.GetHashCode();

        /// <inheritdoc />
        public bool Equals(ReadOnlyTensor3D<T>? other) => _valueSemantics.Equals(other);

        /// <inheritdoc />
        public override string ToString() => $"Read Only Tensor 3D (Depth: {Depth}, Rows: {RowCount}, Columns: {ColumnCount}) {CreateValuePreview()}";

        /// <inheritdoc />
        public override ReadOnlySpan<byte> DataAsBytes => GetDataAsBytes(ReadOnlySegment, Depth, RowCount, ColumnCount);

        internal static ReadOnlySpan<byte> GetDataAsBytes(IReadOnlyNumericSegment<T> segment, uint depth, uint rowCount, uint columnCount)
            => CreateDataWithHeader(segment, columnCount, rowCount, depth);

        /// <inheritdoc />
        protected override ReadOnlyTensor3D<T> Create(MemoryOwner<T> memory)
        {
            try {
                return new ReadOnlyTensor3D<T>(memory.Span.ToArray(), Depth, RowCount, ColumnCount);
            }
            finally {
                memory.Dispose();
            }
        }
    }
}
