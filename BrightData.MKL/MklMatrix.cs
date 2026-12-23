using BrightData.LinearAlgebra;
using MKLNET;

namespace BrightData.MKL
{
    /// <inheritdoc />
    /// <inheritdoc />
    public unsafe class MklMatrix(INumericSegment<float> data, uint rows, uint columns, MklLinearAlgebraProvider lap) 
        : MutableMatrix<float, MklLinearAlgebraProvider>(data, rows, columns, lap)
    {

        /// <inheritdoc />
        public override IMatrix<float> Create(INumericSegment<float> segment) => new MklMatrix(segment, RowCount, ColumnCount, Lap);

        /// <inheritdoc />
        public override IMatrix<float> Transpose()
        {
            var rows = (UIntPtr)RowCount;
            var cols = (UIntPtr)ColumnCount;

            var ret = Lap.Copy(Segment, false, (size, a, r) => {
                var ap = new Span<float>(a, size);
                var rp = new Span<float>(r, size);
                ap.CopyTo(rp);
                Blas.imatcopy(
                    LayoutChar.ColMajor,
                    TransChar.Yes,
                    rows,
                    cols,
                    1f,
                    rp,
                    rows,
                    cols
                );
            });
            return Lap.CreateMatrix(ColumnCount, RowCount, ret);
        }

        /// <inheritdoc />
        public override IMatrix<float> Multiply(IMatrix<float> other)
        {
            Helper.ValidateMultiplySizes(nameof(Multiply), ColumnCount, other.RowCount);

            int rowsA = (int)RowCount, 
                columnsARowsB = (int)ColumnCount, 
                columnsB = (int)other.ColumnCount
                ;
            var ret = Lap.ApplyWithNewSize(Segment, other.Segment, RowCount * other.ColumnCount, false, (a, b, r) => {
                Blas.Unsafe.gemm(
                    Layout.ColMajor,
                    Trans.No,
                    Trans.No,
                    rowsA,
                    columnsB,
                    columnsARowsB,
                    1f,
                    a,
                    rowsA,
                    b,
                    columnsARowsB,
                    0f,
                    r,
                    rowsA
                );
            });
            return Lap.CreateMatrix(RowCount, other.ColumnCount, ret);
        }

        /// <inheritdoc />
        public override IMatrix<float> TransposeThisAndMultiply(IMatrix<float> other)
        {
            Helper.ValidateMultiplySizes(nameof(TransposeThisAndMultiply), RowCount, other.RowCount);

            int rowsA = (int)RowCount, 
                columnsA = (int)ColumnCount, 
                columnsB = (int)other.ColumnCount, 
                rowsB = (int)other.RowCount
                ;
            var ret = Lap.ApplyWithNewSize(Segment, other.Segment, ColumnCount * other.ColumnCount, false, (a, b, r) => {
                Blas.Unsafe.gemm(
                    Layout.ColMajor,
                    Trans.Yes,
                    Trans.No,
                    columnsA,
                    columnsB,
                    rowsB,
                    1f,
                    a,
                    rowsA,
                    b,
                    rowsB,
                    0f,
                    r,
                    columnsA
                );
            });
            return Lap.CreateMatrix(ColumnCount, other.ColumnCount, ret);
        }

        /// <inheritdoc />
        public override IMatrix<float> TransposeAndMultiply(IMatrix<float> other)
        {
            Helper.ValidateMultiplySizes(nameof(TransposeAndMultiply), ColumnCount, other.ColumnCount);

            int rowsA = (int)RowCount, 
                columnsARowsB = (int)ColumnCount, 
                rowsB = (int)other.RowCount
                ;
            var ret = Lap.ApplyWithNewSize(Segment, other.Segment, RowCount * other.RowCount, false, (a, b, r) => {
                Blas.Unsafe.gemm(
                    Layout.ColMajor,
                    Trans.No,
                    Trans.Yes,
                    rowsA,
                    rowsB,
                    columnsARowsB,
                    1f,
                    a,
                    rowsA,
                    b,
                    rowsB,
                    0f,
                    r,
                    rowsA
                );
            });
            return Lap.CreateMatrix(RowCount, other.RowCount, ret);
        }

        /// <inheritdoc />
        public override (IMatrix<float> Q, IMatrix<float> R) Qr()
        {
            var rows = (int)RowCount;
            var cols = (int)ColumnCount;
            var k = Math.Min(rows, cols);
            // geqrf overwrites its input, so always hand it a private copy.
            var buffer = Segment.ToNewArray();
            var tau = new float[k];

            var ret = Lapack.geqrf(Layout.ColMajor, rows, cols, buffer, rows, tau);
            if (ret != 0)
                throw new Exception("Failed to compute QR factorization");

            // orgqr generates the explicit (thin) Q from the factored matrix.
            var qBuffer = new float[rows * k];
            Array.Copy(buffer, qBuffer, rows * k);
            ret = Lapack.orgqr(Layout.ColMajor, rows, k, k, qBuffer, rows, tau);
            if (ret != 0)
                throw new Exception("Failed to generate Q from QR factorization");

            var q = Lap.CreateMatrix((uint)rows, (uint)k, Lap.CreateSegment(qBuffer));
            var r = Lap.CreateMatrix((uint)k, (uint)cols, (i, j) => i <= j ? buffer[(int)j * rows + (int)i] : 0f);
            return (q, r);
        }

        /// <inheritdoc />
        public override (IMatrix<float> U, IVector<float> S, IMatrix<float> VT) Svd()
        {
            var rows = (int)RowCount;
            var cols = (int)ColumnCount;
            var mn = Math.Min(rows, cols);
            // gesvd overwrites its input matrix during bidiagonalisation, so always hand it a private
            // copy - reusing the segment's live array would corrupt the source matrix.
            var buffer = Segment.ToNewArray();

            var s = Lap.CreateSegment((uint)mn, false);
            var u = Lap.CreateSegment((uint)(rows * rows), false);
            var vt = Lap.CreateSegment((uint)(cols * cols), false);
            using var rWork = Lap.CreateSegment((uint)mn, false);

            var ret = Lapack.gesvd(
                Layout.ColMajor,
                'A',
                'A',
                rows,
                cols,
                buffer,
                rows,
                s.GetUnderlyingArray().Array!,
                u.GetUnderlyingArray().Array!,
                rows,
                vt.GetUnderlyingArray().Array!,
                cols,
                rWork.GetUnderlyingArray().Array!
            );
            if (ret != 0)
                throw new Exception("Failed to compute SVD");

            return (
                Lap.CreateMatrix((uint)rows, (uint)rows, u),
                Lap.CreateVector(s),
                Lap.CreateMatrix((uint)cols, (uint)cols, vt)
            );
        }
    }
}
