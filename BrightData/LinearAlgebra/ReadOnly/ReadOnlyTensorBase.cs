using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using BrightData.Helper;
using CommunityToolkit.HighPerformance.Buffers;

namespace BrightData.LinearAlgebra.ReadOnly
{
    /// <summary>
    /// Read only tensor base class
    /// </summary>
    /// <param name="segment"></param>
    /// <typeparam name="T"></typeparam>
    /// <typeparam name="TT"></typeparam>
    public abstract class ReadOnlyTensorBase<T, TT>(IReadOnlyNumericSegment<T> segment) : IReadOnlyTensorType<T, TT>, IHaveDataAsReadOnlyByteSpan, IHaveReadOnlyContiguousMemory<T>
        where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
        where TT : IReadOnlyTensor<T>
    {
        /// <inheritdoc />
        public IReadOnlyNumericSegment<T> ReadOnlySegment { get; protected set; } = segment;

        /// <inheritdoc />
        public ReadOnlySpan<T> GetSpan(ref SpanOwner<T> temp, out bool wasTempUsed) => ReadOnlySegment.GetSpan(ref temp, out wasTempUsed);

        /// <inheritdoc />
        public uint Size => ReadOnlySegment.Size;

        /// <inheritdoc />
        public ReadOnlySpan<T> ReadOnlySpan
        {
            get
            {
                var contiguous = ReadOnlySegment.Contiguous;
                if (contiguous is not null)
                    return contiguous.ReadOnlySpan;
                return ReadOnlySegment.ToNewArray();
            }
        }

        /// <inheritdoc />
        public ReadOnlyMemory<T> ContiguousMemory => ReadOnlySegment.GetMemory();

        /// <summary>
        /// Writes this tensor using the stream serialisation format:
        /// [int: array type marker (1 = vector, 2 = matrix, 3 = 3D tensor, 4 = 4D tensor)]
        /// [uint: dimensions, columns first (a matrix writes the column count then the row count, higher rank tensors also write the depth (and count))]
        /// [bytes: the raw tensor values, little endian]
        /// </summary>
        /// <param name="writer">Writer to write to</param>
        public abstract void WriteTo(BinaryWriter writer);

        /// <summary>
        /// Reads a tensor that was written using <see cref="WriteTo"/>, checking the array type marker
        /// matches the expected value for this tensor type before reading the dimensions and values
        /// </summary>
        /// <param name="context">Context</param>
        /// <param name="reader">Reader to read from</param>
        public abstract void Initialize(BrightDataContext context, BinaryReader reader);

        /// <inheritdoc />
        public T[] ToArray() => ReadOnlySegment.ToNewArray();

        /// <inheritdoc />
        public (T Min, T Max, uint MinIndex, uint MaxIndex) GetMinAndMaxValues() => ReadOnlySegment.ApplyReadOnlySpan(x => x.GetMinAndMaxValues());

        /// <inheritdoc />
        public T Sum() => ReadOnlySegment.ApplyReadOnlySpan(x => x.Sum());

        /// <inheritdoc />
        public T Average() => ReadOnlySegment.ApplyReadOnlySpan(x => x.Average());

        /// <inheritdoc />
        public T L1Norm() => ReadOnlySegment.ApplyReadOnlySpan(x => x.L1Norm());

        /// <inheritdoc />
        public T L2Norm() => ReadOnlySegment.ApplyReadOnlySpan(x => x.L2Norm());

        /// <inheritdoc />
        public bool IsEntirelyFinite() => ReadOnlySegment.ApplyReadOnlySpan(x => x.IsEntirelyFinite());

        /// <inheritdoc />
        public T StdDev(T? mean) => ReadOnlySegment.ApplyReadOnlySpan(x => x.StdDev(mean));

        /// <inheritdoc />
        public T CosineDistance(IReadOnlyTensor<T> other) => ReadOnlySegment.ReduceReadOnlySpans(other.ReadOnlySegment, (x, y) => x.CosineDistance(y));

        /// <inheritdoc />
        public T EuclideanDistance(IReadOnlyTensor<T> other) => ReadOnlySegment.ReduceReadOnlySpans(other.ReadOnlySegment, (x, y) => x.EuclideanDistance(y));

        /// <inheritdoc />
        public T ManhattanDistance(IReadOnlyTensor<T> other) => ReadOnlySegment.ReduceReadOnlySpans(other.ReadOnlySegment, (x, y) => x.ManhattanDistance(y));

        /// <inheritdoc />
        public T MeanSquaredDistance(IReadOnlyTensor<T> other) => ReadOnlySegment.ReduceReadOnlySpans(other.ReadOnlySegment, (x, y) => x.MeanSquaredDistance(y));

        /// <inheritdoc />
        public T SquaredEuclideanDistance(IReadOnlyTensor<T> other) => ReadOnlySegment.ReduceReadOnlySpans(other.ReadOnlySegment, (x, y) => x.SquaredEuclideanDistance(y));

        /// <inheritdoc />
        public T FindDistance(IReadOnlyTensor<T> other, DistanceMetric distance) => ReadOnlySegment.ReduceReadOnlySpans(other.ReadOnlySegment, (x, y) => x.FindDistance(y, distance));

        /// <inheritdoc />
        public T DotProduct(IReadOnlyTensor<T> tensor) => ReadOnlySegment.ReduceReadOnlySpans(tensor.ReadOnlySegment, (x, y) => x.DotProduct(y));

        /// <inheritdoc />
        public TT Add(IReadOnlyTensor<T> other) => Create(ReadOnlySegment.ReduceReadOnlySpans(other.ReadOnlySegment, (x, y) => x.Add(y)));

        /// <inheritdoc />
        public TT Add(IReadOnlyTensor<T> other, T coefficient1, T coefficient2) => Create(ReadOnlySegment.ReduceReadOnlySpans(other.ReadOnlySegment, (x, y) => x.Add(y, coefficient1, coefficient2)));

        /// <inheritdoc />
        public TT Add(T scalar) => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.Add(scalar)));

        /// <inheritdoc />
        public TT Multiply(T scalar) => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.Multiply(scalar)));

        /// <inheritdoc />
        public TT Subtract(IReadOnlyTensor<T> other) => Create(ReadOnlySegment.ReduceReadOnlySpans(other.ReadOnlySegment, (x, y) => x.Subtract(y)));

        /// <inheritdoc />
        public TT Subtract(IReadOnlyTensor<T> other, T coefficient1, T coefficient2) => Create(ReadOnlySegment.ReduceReadOnlySpans(other.ReadOnlySegment, (x, y) => x.Subtract(y, coefficient1, coefficient2)));

        /// <inheritdoc />
        public TT PointwiseMultiply(IReadOnlyTensor<T> other) => Create(ReadOnlySegment.ReduceReadOnlySpans(other.ReadOnlySegment, (x, y) => x.PointwiseMultiply(y)));

        /// <inheritdoc />
        public TT PointwiseDivide(IReadOnlyTensor<T> other) => Create(ReadOnlySegment.ReduceReadOnlySpans(other.ReadOnlySegment, (x, y) => x.PointwiseDivide(y)));

        /// <inheritdoc />
        public TT Sqrt(T? adjustment = null) => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.Sqrt(adjustment ?? Math<T>.AlmostZero)));

        /// <inheritdoc />
        public TT Reverse() => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.Reverse()));

        /// <inheritdoc />
        public TT Abs() => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.Abs()));

        /// <inheritdoc />
        public TT Log() => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.Log()));

        /// <inheritdoc />
        public TT Exp() => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.Exp()));

        /// <inheritdoc />
        public TT Pow(T power) => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.Pow(power)));

        /// <inheritdoc />
        public TT Squared() => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.Squared()));

        /// <inheritdoc />
        public TT Sigmoid() => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.Sigmoid()));

        /// <inheritdoc />
        public TT SigmoidDerivative() => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.SigmoidDerivative()));

        /// <inheritdoc />
        public TT Tanh() => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.Tanh()));

        /// <inheritdoc />
        public TT TanhDerivative() => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.TanhDerivative()));

        /// <inheritdoc />
        public TT Relu() => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.Relu()));

        /// <inheritdoc />
        public TT ReluDerivative() => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.ReluDerivative()));

        /// <inheritdoc />
        public TT LeakyRelu() => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.LeakyRelu()));

        /// <inheritdoc />
        public TT LeakyReluDerivative() => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.LeakyReluDerivative()));

        /// <inheritdoc />
        public TT Gelu() => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.Gelu()));

        /// <inheritdoc />
        public TT GeluDerivative() => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.GeluDerivative()));

        /// <inheritdoc />
        public TT Softmax() => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.Softmax()));

        /// <inheritdoc />
        public IReadOnlyNumericSegment<T> SoftmaxJacobian() => ReadOnlySegment.SoftmaxDerivative();

        /// <inheritdoc />
        public TT CherryPick(params uint[] indices) => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.CherryPickIndices(indices)));

        /// <inheritdoc />
        public TT Map(Func<T, T> mutator) => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.MapParallel(mutator)));

        /// <inheritdoc />
        public TT MapIndexed(Func<uint, T, T> mutator) => Create(ReadOnlySegment.ApplyReadOnlySpan(x => x.MapParallel(mutator)));

        /// <summary>
        /// Returns the tensor data as a read only byte span using the byte span serialisation format:
        /// [uint: dimensions, columns first (a matrix writes the column count then the row count, higher rank tensors also write the depth (and count))]
        /// [bytes: the raw tensor values, little endian]
        /// Unlike the stream format used by <see cref="WriteTo"/>, this format contains no array type marker - it is consumed by
        /// the matching byte span constructor of each tensor type (note that a vector writes no dimension header at all)
        /// </summary>
        public abstract ReadOnlySpan<byte> DataAsBytes { get; }

        /// <summary>
        /// Creates the byte span serialisation format: a header of uint32 dimension values followed by the raw tensor values
        /// </summary>
        /// <param name="segment">Segment containing the tensor values</param>
        /// <param name="header">Dimension values to write to the header, in order (columns first)</param>
        protected static ReadOnlySpan<byte> CreateDataWithHeader(IReadOnlyNumericSegment<T> segment, params uint[] header)
        {
            var headerSize = header.Length * sizeof(uint);
            var buffer = segment.AsBytes();
            var ret = new Span<byte>(new byte[buffer.Length + headerSize]);
            for (var i = 0; i < header.Length; i++)
                BinaryPrimitives.WriteUInt32LittleEndian(ret[(i * sizeof(uint))..], header[i]);
            buffer.CopyTo(ret[headerSize..]);
            return ret;
        }

        /// <summary>
        /// Creates a preview of the first values of this tensor (see <see cref="Consts.DefaultPreviewSize"/>) for use in ToString
        /// </summary>
        protected string CreateValuePreview()
        {
            var preview = String.Join("|", ReadOnlySegment.Values.Take(Consts.DefaultPreviewSize));
            if (Size > Consts.DefaultPreviewSize)
                preview += "|...";
            return preview;
        }

        /// <summary>
        /// Creates a tensor type from a memory owner of T
        /// </summary>
        /// <param name="memory"></param>
        /// <returns></returns>
        protected abstract TT Create(MemoryOwner<T> memory);

        /// <inheritdoc />
        public IEnumerable<T> Values => ReadOnlySegment.Values;
    }
}
