using BrightData.LinearAlgebra;

namespace BrightData.MKL
{
    /// <inheritdoc />
    public class MklTensor3D(INumericSegment<float> data, uint depth, uint rowCount, uint columnCount, MklLinearAlgebraProvider lap)
        : MutableTensor3D<float, MklLinearAlgebraProvider>(data, depth, rowCount, columnCount, lap)
    {
        /// <inheritdoc />
        public override ITensor3D<float> Create(INumericSegment<float> segment) => new MklTensor3D(segment, Depth, RowCount, ColumnCount, Lap);
    }
}
