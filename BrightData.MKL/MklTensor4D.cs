using BrightData.LinearAlgebra;

namespace BrightData.MKL
{
    /// <inheritdoc />
    public class MklTensor4D(INumericSegment<float> data, uint count, uint depth, uint rows, uint columns, MklLinearAlgebraProvider lap)
        : MutableTensor4D<float, MklLinearAlgebraProvider>(data, count, depth, rows, columns, lap)
    {
        /// <inheritdoc />
        public override ITensor4D<float> Create(INumericSegment<float> segment) => new MklTensor4D(segment, Count, Depth, RowCount, ColumnCount, Lap);
    }
}
