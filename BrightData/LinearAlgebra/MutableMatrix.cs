using BrightData.Helper;
using BrightData.LinearAlgebra.ReadOnly;
using BrightData.LinearAlgebra.Segments;
using CommunityToolkit.HighPerformance.Buffers;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Threading.Tasks;

namespace BrightData.LinearAlgebra
{
    /// <summary>
    /// Column major matrix type
    /// </summary>
    /// <typeparam name="LAP"></typeparam>
    /// <typeparam name="T"></typeparam>
    /// <remarks>
    /// Constructor
    /// </remarks>
    /// <param name="data">Tensor segment</param>
    /// <param name="rows">Number of rows</param>
    /// <param name="columns">Number of columns</param>
    /// <param name="lap">Linear algebra provider</param>
    public class MutableMatrix<T, LAP>(INumericSegment<T> data, uint rows, uint columns, LAP lap) : MutableTensorBase<T, IReadOnlyMatrix<T>, IMatrix<T>, LAP>(data, lap), IMatrix<T>
        where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
        where LAP : LinearAlgebraProvider<T>
    {
        /// <inheritdoc />
        public uint RowCount { get; private set; } = rows;

        /// <inheritdoc />
        public uint ColumnCount { get; private set; } = columns;

        /// <inheritdoc />
        public sealed override uint TotalSize { get; protected set; } = ValidateSizes(data, rows, columns);

        /// <summary>
        /// Calculates the total size from the declared shape, validating (in debug builds) that it
        /// matches the segment size - matching the guards in the MutableTensor3D / MutableTensor4D constructors.
        /// </summary>
        static uint ValidateSizes(INumericSegment<T> segment, uint rowCount, uint columnCount)
        {
            var total = rowCount * columnCount;
#if DEBUG
            if (segment.Size != total)
                throw new ArgumentException("Sizes do not align");
#endif
            return total;
        }

        /// <inheritdoc />
        public sealed override uint[] Shape
        {
            get => [ColumnCount, RowCount];
            protected set
            {
                ColumnCount = value[0];
                RowCount = value[1];
                TotalSize = RowCount * ColumnCount;
            }
        }

        /// <inheritdoc cref="IMatrix{T}" />
        public T this[int rowY, int columnX]
        {
            get => Segment[columnX * RowCount + rowY];
            set => Segment[columnX * RowCount + rowY] = value;
        }

        /// <inheritdoc cref="IMatrix{T}" />
        public T this[uint rowY, uint columnX]
        {
            get => Segment[columnX * RowCount + rowY];
            set => Segment[columnX * RowCount + rowY] = value;
        }

        /// <inheritdoc />
        public T this[long rowY, long columnX]
        {
            get => Segment[columnX * RowCount + rowY];
            set => Segment[columnX * RowCount + rowY] = value;
        }

        /// <inheritdoc />
        public T this[ulong rowY, ulong columnX]
        {
            get => Segment[columnX * RowCount + rowY];
            set => Segment[columnX * RowCount + rowY] = value;
        }

        /// <inheritdoc />
        public INumericSegment<T> GetRow(uint index)
        {
            if (index >= RowCount)
                throw new ArgumentOutOfRangeException(nameof(index), $"Number of rows is {RowCount} but index {index} was requested");
            return new MutableTensorSegmentWrapper<T>(Segment, index, RowCount, ColumnCount);
        }

        /// <inheritdoc />
        public virtual INumericSegment<T> GetColumn(uint index)
        {
            if (index >= ColumnCount)
                throw new ArgumentOutOfRangeException(nameof(index), $"Number of columns is {ColumnCount} but index {index} was requested");
            return new MutableTensorSegmentWrapper<T>(Segment, index * RowCount, 1, RowCount);
        }

        /// <inheritdoc />
        public virtual IReadOnlyNumericSegment<T> GetReadOnlyRow(uint index)
        {
            if (index >= RowCount)
                throw new ArgumentOutOfRangeException(nameof(index), $"Number of rows is {RowCount} but index {index} was requested");
            return new ReadOnlyTensorSegmentWrapper<T>(Segment, index, RowCount, ColumnCount);
        }

        /// <inheritdoc />
        public virtual IReadOnlyNumericSegment<T> GetReadOnlyColumn(uint index)
        {
            if (index >= ColumnCount)
                throw new ArgumentOutOfRangeException(nameof(index), $"Number of columns is {ColumnCount} but index {index} was requested");
            return new ReadOnlyTensorSegmentWrapper<T>(Segment, index * RowCount, 1, RowCount);
        }

        /// <inheritdoc />
        public ReadOnlySpan<T> GetRowSpan(uint rowIndex, ref SpanOwner<T> temp) => GetReadOnlyRow(rowIndex).GetSpan(ref temp, out var _);

        /// <inheritdoc />
        public ReadOnlySpan<T> GetColumnSpan(uint columnIndex)
        {
            if (columnIndex >= ColumnCount)
                throw new ArgumentOutOfRangeException(nameof(columnIndex), $"Number of columns is {ColumnCount} but index {columnIndex} was requested");
            if (Segment.Contiguous is not null) {
                var ret = Segment.Contiguous.ReadOnlySpan;
                return ret.Slice((int)(columnIndex * RowCount), (int)RowCount);
            }
            using var column = GetReadOnlyColumn(columnIndex);
            return column.ToNewArray();
        }

        /// <inheritdoc />
        public override IMatrix<T> Create(INumericSegment<T> segment) => Lap.CreateMatrix(RowCount, ColumnCount, segment);

        /// <inheritdoc />
        public virtual IMatrix<T> Transpose()
        {
            var (buffer, rowCount, columnCount) = ReadOnlySegment.ApplyReadOnlySpan(x => x.Transpose(RowCount, ColumnCount));
            return new MutableMatrix<T, LAP>(new ArrayPoolTensorSegment<T>(buffer), rowCount, columnCount, Lap);
        }

        IReadOnlyMatrix<T> IReadOnlyMatrix<T>.Transpose()
        {
            var (segment, rowCount, columnCount) = ReadOnlySegment.Transpose(RowCount, ColumnCount);
            return new ReadOnlyMatrix<T>(segment, rowCount, columnCount);
        }

        /// <inheritdoc />
        public virtual IVector<T> GetDiagonal()
        {
            if (RowCount != ColumnCount)
                throw new InvalidOperationException("Diagonal can only be found from square matrices");
            return Lap.CreateVector(RowCount, i => this[i, i]);
        }

        /// <inheritdoc />
        public virtual IVector<T> RowSums()
        {
            var rows = this.AllRowsAsReadOnly(false);
            return Lap.CreateVector(RowCount, i => rows[i].Sum());
        }

        /// <inheritdoc />
        public virtual IVector<T> ColumnSums()
        {
            var columns = this.AllColumnsAsReadOnly(false);
            return Lap.CreateVector(ColumnCount, i => columns[i].Sum());
        }

        /// <inheritdoc />
        public virtual IVector<T> Multiply(IVector<T> vector)
        {
            using var temp = vector.Reshape(null, 1);
            using var temp2 = Multiply(temp);
            return temp2.Reshape();
        }

        /// <summary>
        /// Output-element threshold below which the transpose-free AXPY multiply path is used.
        /// Above this the dot-product kernel + transpose wins (see the Phase 0 spike results in
        /// plans/TransposeAllocationOptimisation.md: AXPY ≈ dot kernel or faster at ≤ 1024²,
        /// 1.8× slower at 2048² on a Core Ultra 7 265K).
        /// </summary>
        const long MaxOutputElementsForAxpyMultiply = 1L << 20; // 1024 * 1024

        /// <summary>
        /// T11: minimum multiply work (output elements × reduction length, i.e. FMAs) before a
        /// GEMM/GEMV/broadcast kernel is dispatched to <see cref="Parallel"/>. Gating on *work*
        /// rather than output area avoids paying tile-dispatch overhead for thin reductions
        /// (large M·N but tiny K) where a serial pass wins.
        /// </summary>
        const long MinimumGemmWorkForParallel = 1L << 18;

        /// <inheritdoc />
        public virtual IMatrix<T> MultiplyWithBias(IMatrix<T> other, IReadOnlyNumericSegment<T> bias)
        {
            if (ColumnCount != other.RowCount)
                throw new ArgumentException("Matrix sizes do not agree");
            if (bias.Size < other.ColumnCount)
                throw new ArgumentException($"Expected a bias segment with at least {other.ColumnCount} entries, got {bias.Size}");

            // The fused epilogue only exists in the host AXPY kernels. GEMV, above-threshold
            // sizes, and non host-resident segments (device-backed) fall back to the virtual
            // Multiply + AddToEachRow pair, so provider overrides (Cuda/MKL) keep their own paths.
            if (other.ColumnCount == 1
                || (long)RowCount * other.ColumnCount > MaxOutputElementsForAxpyMultiply
                || Segment.Contiguous is null) {
                var ret = Multiply(other);
                ret.AddToEachRow(bias);
                return ret;
            }

            SpanOwner<T> biasTemp = SpanOwner<T>.Empty;
            var allocatedBiasTemp = false;
            ReadOnlySpan<T> biasSpan;
            if (bias.Contiguous is { } contiguous)
                biasSpan = contiguous.ReadOnlySpan;
            else {
                biasTemp = SpanOwner<T>.Allocate((int)bias.Size);
                allocatedBiasTemp = true;
                bias.CopyTo(biasTemp.Span);
                biasSpan = biasTemp.Span;
            }

            try {
                return MultiplyNoTranspose(Lap, this, other, biasSpan);
            }
            finally {
                if (allocatedBiasTemp)
                    biasTemp.Dispose();
            }
        }

        /// <inheritdoc />
        public virtual IMatrix<T> Multiply(IMatrix<T> other)
        {
            if (ColumnCount != other.RowCount)
                throw new ArgumentException("Matrix sizes do not agree");

            // GEMV fast path (T3): a single output column is one accumulation vector with one
            // broadcast scalar per k — transpose-free at *every* size, so it is checked before
            // the AXPY threshold (the dot+transpose fallback would pay a full M-element transpose).
            if (other.ColumnCount == 1)
                return GemvNoTranspose(Lap, this, other);

            // AXPY path reads both operands in their natural column-major layout (no transpose,
            // no scratch copy) — used for small-to-medium output sizes.
            if ((long)RowCount * other.ColumnCount <= MaxOutputElementsForAxpyMultiply)
                return MultiplyNoTranspose(Lap, this, other, bTransposed: false);

            // transpose so that we can get contiguous vectors
            using var transposedThis = Transpose();
            return MultiplyWithThisTransposed(Lap, transposedThis, other);
        }

        /// <inheritdoc />
        public virtual IMatrix<T> TransposeAndMultiply(IMatrix<T> other)
        {
            if (ColumnCount != other.ColumnCount)
                throw new ArgumentException("Matrix sizes do not agree");

            // GEMV fast path (T3): otherᵀ has a single column exactly when other has a single row.
            if (other.RowCount == 1)
                return GemvNoTranspose(Lap, this, other, true);

            // AXPY path reads `other` in its natural layout via a strided B operand — avoids
            // BOTH transposes the fallback path pays (otherᵀ, then this internally).
            if ((long)RowCount * other.RowCount <= MaxOutputElementsForAxpyMultiply)
                return MultiplyNoTranspose(Lap, this, other, bTransposed: true);

            using var transposed = other.Transpose();
            return Multiply(transposed);
        }

        /// <inheritdoc />
        public virtual IMatrix<T> TransposeThisAndMultiply(IMatrix<T> other)
        {
            if (RowCount != other.RowCount)
                throw new ArgumentException("Matrix sizes do not agree");
            return MultiplyWithThisTransposed(Lap, this, other);
        }

        /// <inheritdoc />
        public void MapIndexedInPlace(Func<uint, uint, T, T> mutator)
        {
            var ret = Segment.MapParallel((ind, val) => {
                var i = ind % RowCount;
                var j = ind / RowCount;
                return mutator(i, j, val);
            });
            try {
                ret.CopyTo(Segment);
            }
            finally {
                ret.Release();
            }
        }

        /// <inheritdoc />
        public virtual (IMatrix<T> Left, IMatrix<T> Right) SplitAtColumn(uint columnIndex)
        {
            var ret1 = Lap.CreateMatrix(RowCount, columnIndex, (x, y) => this[x, y]);
            var ret2 = Lap.CreateMatrix(RowCount, ColumnCount - columnIndex, (x, y) => this[x, columnIndex + y]);
            return (ret1, ret2);
        }

        /// <inheritdoc />
        public virtual (IMatrix<T> Top, IMatrix<T> Bottom) SplitAtRow(uint rowIndex)
        {
            var ret1 = Lap.CreateMatrix(rowIndex, ColumnCount, (x, y) => this[x, y]);
            var ret2 = Lap.CreateMatrix(RowCount - rowIndex, ColumnCount, (x, y) => this[rowIndex + x, y]);
            return (ret1, ret2);
        }

        /// <inheritdoc />
        public virtual IMatrix<T> ConcatBelow(IMatrix<T> bottom)
        {
            Debug.Assert(ColumnCount == bottom.ColumnCount);
            return Lap.CreateMatrix(RowCount + bottom.RowCount, ColumnCount, (x, y) => {
                var m = x >= RowCount ? bottom : this;
                return m[x >= RowCount ? x - RowCount : x, y];
            });
        }

        /// <inheritdoc />
        public virtual IMatrix<T> ConcatRight(IMatrix<T> right)
        {
            Debug.Assert(RowCount == right.RowCount);
            return Lap.CreateMatrix(RowCount, ColumnCount + right.ColumnCount, (x, y) => {
                var m = y >= ColumnCount ? right : this;
                return m[x, y >= ColumnCount ? y - ColumnCount : y];
            });
        }

        /// <inheritdoc />
        public virtual (IMatrix<T> Q, IMatrix<T> R) Qr()
        {
            // Thin QR via Householder reflectors. Provider-agnostic (indexer based), so the
            // standard, MKL and CUDA matrix types all inherit a correct implementation; the
            // latter two override with native LAPACK / cuSOLVER calls.
            if (RowCount == 0 || ColumnCount == 0)
                throw new InvalidOperationException("Cannot compute QR of empty matrix");

            uint m = RowCount, n = ColumnCount, k = Math.Min(m, n);
            using var a = Lap.CreateMatrix(m, n, (r, c) => this[r, c]);
            var tau = new T[k];
            var v0 = new T[k];

            for (uint j = 0; j < k; j++) {
                T normSq = T.Zero;
                for (uint i = j; i < m; i++)
                    normSq += a[i, j] * a[i, j];
                var norm = Math<T>.Sqrt(normSq);
                if (norm == T.Zero) {
                    tau[j] = T.Zero;
                    continue;
                }

                // Reflector H = I - tau * v * v^T mapping the column to alpha * e1.
                var alpha = a[j, j] >= T.Zero ? -norm : norm;
                v0[j] = a[j, j] - alpha;
                T vDot = v0[j] * v0[j];
                for (uint i = j + 1; i < m; i++)
                    vDot += a[i, j] * a[i, j];
                tau[j] = (T.One + T.One) / vDot;

                // Apply H to the trailing columns.
                for (uint c = j + 1; c < n; c++) {
                    T w = v0[j] * a[j, c];
                    for (uint i = j + 1; i < m; i++)
                        w += a[i, j] * a[i, c];
                    var factor = tau[j] * w;
                    a[j, c] -= factor * v0[j];
                    for (uint i = j + 1; i < m; i++)
                        a[i, c] -= factor * a[i, j];
                }
                a[j, j] = alpha; // diagonal of R; v survives below the diagonal
            }

            // Q is the product of the reflectors applied to the identity, in reverse order.
            var q = Lap.CreateMatrix(m, k, false);
            for (uint i = 0; i < m; i++)
                for (uint c = 0; c < k; c++)
                    q[i, c] = i == c ? T.One : T.Zero;

            for (int jj = (int)k - 1; jj >= 0; jj--) {
                uint j = (uint)jj;
                if (tau[j] == T.Zero)
                    continue;
                for (uint c = 0; c < k; c++) {
                    T w = v0[j] * q[j, c];
                    for (uint i = j + 1; i < m; i++)
                        w += a[i, j] * q[i, c];
                    var factor = tau[j] * w;
                    q[j, c] -= factor * v0[j];
                    for (uint i = j + 1; i < m; i++)
                        q[i, c] -= factor * a[i, j];
                }
            }

            var r = Lap.CreateMatrix(k, n, false);
            for (uint i = 0; i < k; i++)
                for (uint c = 0; c < n; c++)
                    r[i, c] = i <= c ? a[i, c] : T.Zero;

            return (q, r);
        }

        /// <inheritdoc />
        public virtual (IMatrix<T> U, IVector<T> S, IMatrix<T> VT) Svd()
        {
            // For a matrix A, compute SVD: A = U * S * V^T using Jacobi eigenvalue decomposition on
            // the better-conditioned Gram matrix (A^T A for tall/square, A A^T for wide), which yields
            // the singular values and one set of singular vectors; the other is derived from A.
            
            if (RowCount == 0 || ColumnCount == 0)
                throw new InvalidOperationException("Cannot compute SVD of empty matrix");

            uint eigenSize = Math.Min(RowCount, ColumnCount);
            // rows < columns means the matrix is wider than it is tall.
            bool wide = RowCount < ColumnCount;
            
            // Compute the better-conditioned Gram matrix, which is eigenSize x eigenSize in both cases,
            // using the vectorised (and parallel) GEMM path:
            //   - tall/square (rows >= columns): G = A^T A (columns x columns); eigenvectors give V
            //   - wide (rows < columns):         G = A A^T (rows x rows);    eigenvectors give U
            // A^T A is rank-deficient for a wide matrix (rank <= rows < columns), which the Jacobi
            // eigensolver does not handle reliably, so wide matrices use the full-rank A A^T instead.
            IMatrix<T> gram;
            if (wide) {
                using var aT = Transpose();
                gram = Multiply(aT);
            } else {
                gram = TransposeThisAndMultiply(this);
            }
            
            try {
                // Compute eigenvalues and eigenvectors of the symmetric Gram matrix
                var (eigenValues, eigenVectors) = ComputeEigenDecomposition(gram);
                
                try {
                    // Singular values are square roots of eigenvalues
                    using var singularValues = Lap.CreateVector(eigenSize, false);
                    for (uint i = 0; i < eigenSize; i++) {
                        var ev = eigenValues[i];
                        singularValues[i] = Math<T>.Sqrt(Math<T>.Max(ev, T.Zero));
                    }
                    
                    // Sort singular values in descending order
                    var sortedIndices = Enumerable.Range(0, (int)eigenSize)
                        .OrderByDescending(i => singularValues[(uint)i])
                        .Select(i => (uint)i)
                        .ToArray();
                    
                    // Reorder singular values and eigenvectors (V)
                    var sortedSingularValues = Lap.CreateVector(eigenSize, false);
                    IMatrix<T> sortedEigenVectors;

                    using (eigenVectors) {
                        sortedEigenVectors = Lap.CreateMatrix(eigenSize, eigenSize, false);
                        for (uint i = 0; i < eigenSize; i++) {
                            var origIdx = sortedIndices[i];
                            // Use the singular values (square roots) for the reordered values
                            sortedSingularValues[i] = singularValues[origIdx];
                            using var col = eigenVectors.GetColumn(origIdx);
                            col.CopyTo(sortedEigenVectors.GetColumn(i));
                        }
                    }

                    IVector<T> singularValuesVec = sortedSingularValues;

                    if (wide) {
                        // For a wide matrix the Gram matrix was A A^T, so sortedEigenVectors is U
                        // (rows x eigenSize); recover V = A^T U S^-1 (columns x eigenSize) instead.
                        using var aTU = Transpose();
                        var avt = aTU.Multiply(sortedEigenVectors);
                        try {
                            using var vWide = Lap.CreateMatrix(ColumnCount, eigenSize, false);
                            for (uint i = 0; i < eigenSize; i++) {
                                var sVal = singularValuesVec[i];
                                if (Math<T>.IsZero(sVal)) {
                                    // Handle zero singular value
                                    vWide.GetColumn(i).Clear();
                                } else {
                                    using var col = avt.GetColumn(i);
                                    col.ApplySpan(true, x => x.MultiplyInPlace(T.One / sVal));
                                    col.CopyTo(vWide.GetColumn(i));
                                }
                            }
                            // U is the eigenvector matrix itself; VT = V^T
                            return (sortedEigenVectors, singularValuesVec, vWide.Transpose());
                        }
                        finally {
                            avt.Dispose();
                        }
                    }

                    // Tall/square: the Gram matrix was A^T A, so sortedEigenVectors is V
                    // (columns x eigenSize); compute U = A V S^-1.
                    // First compute AV = A * V, then divide each column by corresponding singular value
                    IMatrix<T> vMatrix = sortedEigenVectors;
                    using var tempV = vMatrix;
                    IMatrix<T> av = Multiply(tempV);
                    
                    try {
                        var uMatrix = Lap.CreateMatrix(RowCount, eigenSize, false);
                        for (uint i = 0; i < eigenSize; i++) {
                            var sVal = singularValuesVec[i];
                            if (Math<T>.IsZero(sVal)) {
                                // Handle zero singular value
                                uMatrix.GetColumn(i).Clear();
                            } else {
                                using var col = av.GetColumn(i);
                                col.ApplySpan(true, x => x.MultiplyInPlace(T.One / sVal));
                                col.CopyTo(uMatrix.GetColumn(i));
                            }
                        }
                        
                        return (uMatrix, singularValuesVec, vMatrix.Transpose());
                    }
                    finally {
                        av.Dispose();
                    }
                }finally
                {
                    eigenValues.Dispose();
                }
            }
            finally {
                gram.Dispose();
            }
        }

        /// <summary>
        /// Computes eigenvalue decomposition of a symmetric matrix using Jacobi method
        /// </summary>
        /// <param name="matrix">Symmetric matrix</param>
        /// <returns>Tuple of (eigenvalues, eigenvectors)</returns>
        (IVector<T> EigenValues, IMatrix<T> EigenVectors) ComputeEigenDecomposition(IMatrix<T> matrix)
        {
            var size = matrix.RowCount;
            
            if (size == 0)
                throw new ArgumentException("Matrix size must be greater than 0");
            
            if (matrix.ColumnCount != size)
                throw new ArgumentException("Matrix must be square");
            
            // Initialize eigenvector matrix as identity
            IMatrix<T> v = Lap.CreateMatrix(size, size, true);
            try {
                for (uint i = 0; i < size; i++)
                    v[i, i] = T.One;
                
                // Copy input matrix to work on it
                using var a = Lap.CreateMatrix(size, size, false);
                matrix.CopyTo(a);
                
                // Jacobi eigenvalue decomposition
                const int MaxIterations = 100;
                T Epsilon = ComputeTolerance(matrix);
                
                for (int iter = 0; iter < MaxIterations; iter++) {
                    // Find largest off-diagonal element
                    T maxVal = T.Zero;
                    uint p = 0, q = 0;
                    
                    for (uint i = 0; i < size - 1; i++) {
                        for (uint j = i + 1; j < size; j++) {
                            var val = Math<T>.Abs(a[i, j]);
                            if (val > maxVal) {
                                maxVal = val;
                                p = i;
                                q = j;
                            }
                        }
                    }
                    
                    // Check convergence. Also stop when no off-diagonal element remains (maxVal == 0):
                    // a diagonal matrix is already fully decomposed, and continuing would run a
                    // degenerate rotation with the default p == q == 0 that corrupts the diagonal and
                    // the eigenvector matrix while wasting iterations.
                    if (maxVal < Epsilon || maxVal == T.Zero)
                        break;
                    
                    // Compute rotation angle
                    var app = a[p, p];
                    var aqq = a[q, q];
                    var apq = a[p, q];
                    
                    var phi = (aqq - app) / ((T.One + T.One) * apq);
                    // When app == aqq, phi == 0. Math.Sign(0) == 0 would give tau == 0 and hence a
                    // degenerate identity rotation (c == 1, s == 0) that never annihilates the
                    // off-diagonal element - Jacobi would then spin without converging and return the
                    // un-rotated diagonal as eigenvalues. Resolve the sign to +1 so the correct
                    // 45-degree rotation (tau == 1) is applied instead.
                    var sign = phi < T.Zero ? -T.One : T.One;
                    var tau = sign / (Math<T>.Abs(phi) + Math<T>.Sqrt(T.One + phi * phi));
                    var c = T.One / Math<T>.Sqrt(T.One + tau * tau);
                    var s = tau * c;
                    
                    // Apply Jacobi rotation
                    ApplyJacobiRotation(a, v, p, q, c, s, size);
                }
                
                // Extract eigenvalues from diagonal
                var eigenValues = Lap.CreateVector(size, false);
                for (uint i = 0; i < size; i++)
                    eigenValues[i] = a[i, i];
                
                return (eigenValues, v);
            }
            catch {
                v.Dispose();
                throw;
            }

            static T ComputeTolerance(IMatrix<T> matrix)
            {
                // Use the Frobenius norm of the off-diagonal elements as the tolerance
                var size = matrix.RowCount;
                T sumOfSquares = T.Zero;
                int count = 0;
                
                for (uint i = 0; i < size; i++)
                {
                    for (uint j = 0; j < size; j++)
                    {
                        if (i != j) // Off-diagonal elements
                        {
                            var val = matrix[i, j];
                            sumOfSquares += val * val;
                            count++;
                        }
                    }
                }
                
                if (count == 0) 
                    return T.Zero;
                
                // Root mean square of off-diagonal elements
                var rms = Math<T>.Sqrt(sumOfSquares / T.CreateSaturating(count));
                
                // Use a small multiple of machine epsilon scaled by the matrix norm
                return rms * Math<T>.AlmostZero * T.CreateSaturating(100);
            }
        }

        /// <summary>
        /// Applies Jacobi rotation to matrix
        /// </summary>
        static void ApplyJacobiRotation(IMatrix<T> a, IMatrix<T> v, uint p, uint q, T c, T s, uint size)
        {
            // Store affected elements before modification
            var app = a[p, p];
            var aqq = a[q, q];
            var apq = a[p, q];
            
            // Compute rotated diagonal elements using standard Jacobi formulas
            var sin2 = c * s;

            // new_app = c^2*app - 2*c*s*apq + s^2*aqq
            // new_aqq = s^2*app + 2*c*s*apq + c^2*aqq
            a[p, p] = app * c * c - apq * Math<T>.Two * sin2 + aqq * s * s;
            a[q, q] = app * s * s + apq * Math<T>.Two * sin2 + aqq * c * c;
            a[p, q] = T.Zero;
            a[q, p] = T.Zero;
            
            // Compute rotated off-diagonal elements
            for (uint i = 0; i < size; i++) {
                if (i != p && i != q) {
                    var ap_i = a[p, i];
                    var aq_i = a[q, i];
                    
                    a[p, i] = c * ap_i + s * aq_i;
                    a[q, i] = -s * ap_i + c * aq_i;
                    a[i, p] = a[p, i];
                    a[i, q] = a[q, i];
                }
            }
            
            // Update eigenvector matrix
            for (uint i = 0; i < size; i++) {
                var vip = v[i, p];
                var viq = v[i, q];
                
                v[i, p] = c * vip + s * viq;
                v[i, q] = -s * vip + c * viq;
            }
        }

        /// <inheritdoc />
        public virtual IMatrix<T> GetNewMatrixFromRows(IEnumerable<uint> rowIndices) => Lap.CreateMatrixFromRows(rowIndices.Select(GetRow).ToArray());

        /// <inheritdoc />
        public virtual IMatrix<T> GetNewMatrixFromColumns(IEnumerable<uint> columnIndices) => Lap.CreateMatrixFromColumns(columnIndices.Select(GetColumn).ToArray());

        /// <inheritdoc />
        public virtual void AddToEachRow(IReadOnlyNumericSegment<T> segment)
        {
            ValidateBroadcastOperand(segment, ColumnCount);
            BroadcastInPlace(segment, true, BroadcastOp.Add);
        }

        /// <inheritdoc />
        public virtual void AddToEachColumn(IReadOnlyNumericSegment<T> segment)
        {
            ValidateBroadcastOperand(segment, RowCount);
            BroadcastInPlace(segment, false, BroadcastOp.Add);
        }

        /// <inheritdoc />
        public virtual void MultiplyEachRowWith(IReadOnlyNumericSegment<T> segment)
        {
            ValidateBroadcastOperand(segment, ColumnCount);
            BroadcastInPlace(segment, true, BroadcastOp.Multiply);
        }

        /// <inheritdoc />
        public virtual void MultiplyEachColumnWith(IReadOnlyNumericSegment<T> segment)
        {
            ValidateBroadcastOperand(segment, RowCount);
            BroadcastInPlace(segment, false, BroadcastOp.Multiply);
        }

        /// <inheritdoc />
        public virtual void SubtractRowVector(IReadOnlyNumericSegment<T> rowVector)
        {
            ValidateBroadcastOperand(rowVector, RowCount);
            BroadcastInPlace(rowVector, false, BroadcastOp.Subtract);
        }

        /// <summary>
        /// Element operation applied by <see cref="BroadcastInPlace"/>.
        /// </summary>
        enum BroadcastOp
        {
            Add,
            Subtract,
            Multiply,
        }

        static void ValidateBroadcastOperand(IReadOnlyNumericSegment<T> operand, uint expectedSize) {
            if (operand.Size < expectedSize)
                throw new ArgumentException($"Expected an operand segment with at least {expectedSize} entries, got {operand.Size}");
        }

        /// <summary>
        /// T8: span/vectorised lowering shared by the five broadcast ops. Column-major layout:
        /// each output column j is the contiguous run <c>data[j * RowCount, +RowCount)</c>. When
        /// <paramref name="operandPerColumn"/> the operand entry <c>operand[j]</c> is broadcast
        /// over column j (row broadcast per the interface docs: matrix[row,col] op= operand[col]);
        /// otherwise the operand is a row vector zipped element-wise against every column
        /// (matrix[row,col] op= operand[row]). Operands that are strided wrappers are
        /// materialised once via <c>GetSpan</c>; a writable backing array is obtained via
        /// <c>GetUnderlyingArray</c>, with an indexer fallback for non host-contiguous segments.
        /// </summary>
        unsafe void BroadcastInPlace(IReadOnlyNumericSegment<T> operand, bool operandPerColumn, BroadcastOp op)
        {
            // Obtain a writable contiguous backing array for this matrix's segment. Direct
            // segments report it directly; a stride-1 wrapper is unwrapped (its values are
            // contiguous at underlying offset + wrapper offset). Anything else (strided views,
            // device-backed segments) uses the indexer lowering.
            var (array, offset, stride) = Segment.GetUnderlyingArray();
            if ((array is null || stride != 1) && Segment is ReadOnlyTensorSegmentWrapper<T> wrapper && wrapper.Stride == 1
                && wrapper.UnderlyingSegment is INumericSegment<T> underlyingSegment && !underlyingSegment.IsWrapper) {
                var (underlyingArray, underlyingOffset, underlyingStride) = underlyingSegment.GetUnderlyingArray();
                if (underlyingArray is not null && underlyingStride == 1) {
                    array = underlyingArray;
                    offset = underlyingOffset + wrapper.Offset;
                    stride = 1u;
                }
            }
            if (array is null || stride != 1) {
                IndexerBroadcast(operand, operandPerColumn, op);
                return;
            }

            SpanOwner<T> operandTemp = SpanOwner<T>.Empty;
            var allocatedOperandTemp = false;
            ReadOnlySpan<T> operandSpan;
            if (operandPerColumn)
                operandSpan = default;
            else if (operand.Contiguous is { } contiguous)
                operandSpan = contiguous.ReadOnlySpan;
            else {
                operandTemp = SpanOwner<T>.Allocate((int)operand.Size);
                allocatedOperandTemp = true;
                operand.CopyTo(operandTemp.Span);
                operandSpan = operandTemp.Span;
            }

            try {
                var m = (int)RowCount;
                fixed (T* dataPtr = array)
                fixed (T* operandPtr = operandSpan) {
                    // Plain pointer-valued locals are capturable by the Parallel lambda; `fixed` locals are not.
                    var dataBase = dataPtr + offset;
                    var opPtr = operandPtr;
                    var parallel = (long)RowCount * ColumnCount >= Consts.MinimumSizeForParallel;
                    if (operandPerColumn) {
                        if (parallel)
                            Parallel.For(0, (int)ColumnCount, j => BroadcastColumn(dataBase + (long)j * m, null, m, operand[j], op));
                        else
                            for (var j = 0; j < (int)ColumnCount; j++)
                                BroadcastColumn(dataBase + (long)j * m, null, m, operand[j], op);
                    }
                    else {
                        if (parallel)
                            Parallel.For(0, (int)ColumnCount, j => BroadcastColumn(dataBase + (long)j * m, opPtr, m, default, op));
                        else
                            for (var j = 0; j < (int)ColumnCount; j++)
                                BroadcastColumn(dataBase + (long)j * m, opPtr, m, default, op);
                    }
                }
            }
            finally {
                if (allocatedOperandTemp)
                    operandTemp.Dispose();
            }

            static void BroadcastColumn(T* p, T* vec, int m, T scalar, BroadcastOp op)
            {
                var vectorSize = Vector<T>.Count;
                var full = m - (m % vectorSize);
                if (vec is null) {
                    var bv = new Vector<T>(scalar);
                    switch (op) {
                        case BroadcastOp.Add:
                            for (var i = 0; i < full; i += vectorSize)
                                Vector.Store(Vector.Load(p + i) + bv, p + i);
                            for (var i = full; i < m; i++)
                                p[i] += scalar;
                            break;
                        case BroadcastOp.Subtract:
                            for (var i = 0; i < full; i += vectorSize)
                                Vector.Store(Vector.Load(p + i) - bv, p + i);
                            for (var i = full; i < m; i++)
                                p[i] -= scalar;
                            break;
                        default:
                            for (var i = 0; i < full; i += vectorSize)
                                Vector.Store(Vector.Load(p + i) * bv, p + i);
                            for (var i = full; i < m; i++)
                                p[i] *= scalar;
                            break;
                    }
                }
                else {
                    switch (op) {
                        case BroadcastOp.Add:
                            for (var i = 0; i < full; i += vectorSize)
                                Vector.Store(Vector.Load(p + i) + Vector.Load(vec + i), p + i);
                            for (var i = full; i < m; i++)
                                p[i] += vec[i];
                            break;
                        case BroadcastOp.Subtract:
                            for (var i = 0; i < full; i += vectorSize)
                                Vector.Store(Vector.Load(p + i) - Vector.Load(vec + i), p + i);
                            for (var i = full; i < m; i++)
                                p[i] -= vec[i];
                            break;
                        default:
                            for (var i = 0; i < full; i += vectorSize)
                                Vector.Store(Vector.Load(p + i) * Vector.Load(vec + i), p + i);
                            for (var i = full; i < m; i++)
                                p[i] *= vec[i];
                            break;
                    }
                }
            }
        }

        /// <summary>
        /// Indexer lowering of <see cref="BroadcastInPlace"/> for segments without a writable
        /// host array (device-backed); mirrors the previous <c>MapIndexedInPlace</c> behaviour.
        /// </summary>
        void IndexerBroadcast(IReadOnlyNumericSegment<T> operand, bool operandPerColumn, BroadcastOp op)
        {
            for (var j = 0u; j < ColumnCount; j++)
                for (var i = 0u; i < RowCount; i++) {
                    var val = this[i, j];
                    var o = operandPerColumn ? operand[j] : operand[i];
                    this[i, j] = op switch {
                        BroadcastOp.Add => val + o,
                        BroadcastOp.Subtract => val - o,
                        _ => val * o,
                    };
                }
        }

        /// <inheritdoc />
        public virtual INumericSegment<T>[] SoftmaxPerRow()
        {
            using var segments = SpanOwner<IReadOnlyNumericSegment<T>>.Allocate((int)RowCount);
            var ptr = segments.Span;
            for (var i = 0; i < RowCount; i++)
                ptr[i] = GetRow((uint)i);
            return Lap.MultiSoftmax(segments.DangerousGetArray());
        }

        /// <inheritdoc />
        public virtual INumericSegment<T>[] SoftmaxDerivativePerRow(IReadOnlyNumericSegment<T>[] rows)
        {
            var derivatives = Lap.MultiSoftmaxDerivative(rows);

            // T9: the old code materialised a full Transpose() purely so that
            // transposed.GetColumnVector(i) could read row i of this matrix — read the rows
            // directly instead (column i of the transpose == row i of the original).
            var ret = new INumericSegment<T>[RowCount];
            for (uint i = 0; i < RowCount; i++) {
                using var derivative = derivatives[i];
                using var row = this.GetRowVector(i);
                using var sm = derivative.Multiply(row);
                ret[i] = sm.Segment;
                sm.Segment.AddRef();
            }

            return ret;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        static unsafe IMatrix<T> MultiplyWithThisTransposed(LinearAlgebraProvider<T> lap, IMatrix<T> transposedThis, IMatrix<T> other)
        {
            var lda = (int)transposedThis.RowCount;
            var ldb = (int)other.RowCount;
            if (lda != ldb)
                throw new ArgumentException("Expected matrix rows to be the same");

            var rowCount = transposedThis.ColumnCount;
            var columnCount = other.ColumnCount;
            var ret = lap.CreateMatrix(rowCount, columnCount, false);

            SpanOwner<T> matrixTemp = SpanOwner<T>.Empty, otherTemp = SpanOwner<T>.Empty;
            var matrixSpan = transposedThis.Segment.GetSpan(ref matrixTemp, out var wasMatrixTempUsed);
            var otherSpan = other.Segment.GetSpan(ref otherTemp, out var wasOtherTempUsed);
            try {
                var retSpan = ret.Segment.Contiguous!.ReadOnlySpan;
                fixed (T* matrixPtr = matrixSpan)
                fixed (T* otherPtr = otherSpan)
                fixed (T* retPtr = retSpan) {
                    if (typeof(T) == typeof(float) && Avx2.IsSupported && Fma.IsSupported)
                        MatrixMultiplyFloat((float*)matrixPtr, (float*)otherPtr, lda, (int)rowCount, (int)columnCount, (float*)retPtr);
                    else
                        MatrixMultiplyTiled3(matrixPtr, otherPtr, lda, rowCount, columnCount, retPtr);
                }
            }
            finally {
                if (wasMatrixTempUsed)
                    matrixTemp.Dispose();
                if (wasOtherTempUsed)
                    otherTemp.Dispose();
            }

            return ret;
        }

        /// <summary>
        /// AXPY (rank-1) multiply entry: computes <c>ret = a * b</c> (or <c>a * bᵀ</c> when
        /// <paramref name="bTransposed"/>) reading both operands in their natural column-major
        /// layout — no transposes and no scratch copies. Requires a.ColumnCount to match the
        /// contracted dimension of b (checked by the caller). When <paramref name="bias"/> is
        /// non-empty (T7), the fused epilogue adds <c>ret[:, j] += bias[j]</c> inside the kernel.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        static unsafe IMatrix<T> MultiplyNoTranspose(LinearAlgebraProvider<T> lap, IMatrix<T> a, IMatrix<T> b, ReadOnlySpan<T> bias = default, bool bTransposed = false)
        {
            var m = a.RowCount;
            var kCount = a.ColumnCount;
            var n = bTransposed ? b.RowCount : b.ColumnCount;
            var ret = lap.CreateMatrix(m, n, false);

            SpanOwner<T> aTemp = SpanOwner<T>.Empty, bTemp = SpanOwner<T>.Empty;
            var aSpan = a.Segment.GetSpan(ref aTemp, out var wasATempUsed);
            var bSpan = b.Segment.GetSpan(ref bTemp, out var wasBTempUsed);

            // T10: when M is a multiple of 1024 the natural lda = M puts every column of `a`
            // on the same L1/L2 cache sets (measured ~20-50% AXPY slowdown at 1024/2048 — see
            // the spike in the plan doc). Pack `a` into a scratch with lda = M + 8 to skew them.
            // Gated to M % 1024 == 0: the A/B showed padding is pure loss at non-power-of-two
            // sizes (e.g. 1000/2000). `ret` keeps the exact M stride (no copy-back); strided-B
            // (`otherᵀ`) reads are unaffected.
            var lda = (int)m;
            SpanOwner<T> aPacked = SpanOwner<T>.Empty;
            var allocatedPacked = false;
            if ((int)m % 1024 == 0 && m > 0 && kCount > 0) {
                lda = (int)m + 8;
                aPacked = SpanOwner<T>.Allocate(lda * (int)kCount);
                allocatedPacked = true;
                var packed = aPacked.Span;
                for (var k = 0; k < (int)kCount; k++)
                    aSpan.Slice(k * (int)m, (int)m).CopyTo(packed.Slice(k * lda, (int)m));
                aSpan = packed;
            }

            try {
                var retSpan = ret.Segment.Contiguous!.ReadOnlySpan;
                fixed (T* aPtr = aSpan)
                fixed (T* bPtr = bSpan)
                fixed (T* retPtr = retSpan)
                fixed (T* biasPtr = bias) {
                    var ldb = (int)b.RowCount;
                    // T6: hardware AXPY instantiations for float and double; generic fallback otherwise.
                    if (Avx2.IsSupported && Fma.IsSupported) {
                        if (typeof(T) == typeof(float))
                            AxpyFloat((float*)aPtr, (float*)bPtr, bTransposed, (int)kCount, (int)m, (int)n, ldb, (float*)retPtr, (float*)biasPtr, lda);
                        else if (typeof(T) == typeof(double))
                            AxpyDouble((double*)aPtr, (double*)bPtr, bTransposed, (int)kCount, (int)m, (int)n, ldb, (double*)retPtr, (double*)biasPtr, lda);
                        else
                            AxpyGeneric(aPtr, bPtr, bTransposed, (int)kCount, (int)m, (int)n, ldb, retPtr, biasPtr, lda);
                    }
                    else
                        AxpyGeneric(aPtr, bPtr, bTransposed, (int)kCount, (int)m, (int)n, ldb, retPtr, biasPtr, lda);
                }
            }
            finally {
                if (allocatedPacked)
                    aPacked.Dispose();
                if (wasATempUsed)
                    aTemp.Dispose();
                if (wasBTempUsed)
                    bTemp.Dispose();
            }

            return ret;
        }

        /// <summary>
        /// GEMV (T3): computes <c>ret = a * b</c> (or <c>a * bᵀ</c> when <paramref name="bTransposed"/>)
        /// where the effective right operand is a single column — one output column accumulated with
        /// vectorised broadcast-scalar FMA over the contiguous columns of <c>a</c>. Transpose-free at
        /// every problem size (unlike the AXPY path it is not size-gated). Requires a.ColumnCount to
        /// match the contracted dimension of b (checked by the caller).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        static unsafe IMatrix<T> GemvNoTranspose(LinearAlgebraProvider<T> lap, IMatrix<T> a, IMatrix<T> b, bool bTransposed = false)
        {
            var m = a.RowCount;
            var kCount = a.ColumnCount;
            var ret = lap.CreateMatrix(m, 1u, false);
    
            SpanOwner<T> aTemp = SpanOwner<T>.Empty, bTemp = SpanOwner<T>.Empty;
            var aSpan = a.Segment.GetSpan(ref aTemp, out var wasATempUsed);
            var bSpan = b.Segment.GetSpan(ref bTemp, out var wasBTempUsed);
            try {
                var retSpan = ret.Segment.Contiguous!.ReadOnlySpan;
                fixed (T* aPtr = aSpan)
                fixed (T* bPtr = bSpan)
                fixed (T* retPtr = retSpan) {
                    // The single b column (j == 0): contiguous for b, row-strided for bᵀ (stride = b.RowCount).
                    var bStride = bTransposed ? (long)b.RowCount : 1L;
                    if (Avx2.IsSupported && Fma.IsSupported) {
                        if (typeof(T) == typeof(float))
                            GemvFloat((float*)aPtr, (float*)bPtr, bStride, (int)kCount, (int)m, (float*)retPtr);
                        else if (typeof(T) == typeof(double))
                            GemvDouble((double*)aPtr, (double*)bPtr, bStride, (int)kCount, (int)m, (double*)retPtr);
                        else
                            GemvGeneric(aPtr, bPtr, bStride, (int)kCount, (int)m, retPtr);
                    }
                    else
                        GemvGeneric(aPtr, bPtr, bStride, (int)kCount, (int)m, retPtr);
                }
            }
            finally {
                if (wasATempUsed)
                    aTemp.Dispose();
                if (wasBTempUsed)
                    bTemp.Dispose();
            }
    
            return ret;
        }
    
        /// <summary>
        /// AVX2+FMA GEMV: 64-row panels (8 ymm accumulators for ILP) processed against the b column,
        /// broadcast scalar-per-k, streamed over a's contiguous columns. Parallelised over row panels.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        internal static unsafe void GemvFloat(float* a, float* b, long bStride, int K, int M, float* ret)
        {
            const int MBLK = 512;
            const int MR = 64;
            var panels = (M + MBLK - 1) / MBLK;
    
            void DoPanel(int ip) {
                var iPanel = ip * MBLK;
                var iPanelEnd = Math.Min(iPanel + MBLK, M);
    
                var iMrEnd = iPanel + ((iPanelEnd - iPanel) / MR) * MR;
                for (var i0 = iPanel; i0 < iMrEnd; i0 += MR) {
                    var acc0 = Vector256<float>.Zero;
                    var acc1 = Vector256<float>.Zero;
                    var acc2 = Vector256<float>.Zero;
                    var acc3 = Vector256<float>.Zero;
                    var acc4 = Vector256<float>.Zero;
                    var acc5 = Vector256<float>.Zero;
                    var acc6 = Vector256<float>.Zero;
                    var acc7 = Vector256<float>.Zero;
                    for (var k = 0; k < K; k++) {
                        var bs = Avx.BroadcastScalarToVector256(b + k * bStride);
                        var pa = a + (long)k * M + i0;
                        acc0 = Fma.MultiplyAdd(bs, Avx.LoadVector256(pa), acc0);
                        acc1 = Fma.MultiplyAdd(bs, Avx.LoadVector256(pa + 8), acc1);
                        acc2 = Fma.MultiplyAdd(bs, Avx.LoadVector256(pa + 16), acc2);
                        acc3 = Fma.MultiplyAdd(bs, Avx.LoadVector256(pa + 24), acc3);
                        acc4 = Fma.MultiplyAdd(bs, Avx.LoadVector256(pa + 32), acc4);
                        acc5 = Fma.MultiplyAdd(bs, Avx.LoadVector256(pa + 40), acc5);
                        acc6 = Fma.MultiplyAdd(bs, Avx.LoadVector256(pa + 48), acc6);
                        acc7 = Fma.MultiplyAdd(bs, Avx.LoadVector256(pa + 56), acc7);
                    }
                    Avx.Store(ret + i0, acc0);
                    Avx.Store(ret + i0 + 8, acc1);
                    Avx.Store(ret + i0 + 16, acc2);
                    Avx.Store(ret + i0 + 24, acc3);
                    Avx.Store(ret + i0 + 32, acc4);
                    Avx.Store(ret + i0 + 40, acc5);
                    Avx.Store(ret + i0 + 48, acc6);
                    Avx.Store(ret + i0 + 56, acc7);
                }
    
                var i8End = iMrEnd + ((iPanelEnd - iMrEnd) / 8) * 8;
                for (var i0 = iMrEnd; i0 < i8End; i0 += 8) {
                    var acc = Vector256<float>.Zero;
                    for (var k = 0; k < K; k++)
                        acc = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(b + k * bStride), Avx.LoadVector256(a + (long)k * M + i0), acc);
                    Avx.Store(ret + i0, acc);
                }
    
                for (var i = i8End; i < iPanelEnd; i++) {
                    var sum = 0f;
                    for (var k = 0; k < K; k++)
                        sum += a[(long)k * M + i] * b[k * bStride];
                    ret[i] = sum;
                }
            }

            if (panels > 1 && (long)M * K >= MinimumGemmWorkForParallel)
                Parallel.For(0, panels, DoPanel);
            else
                for (var ip = 0; ip < panels; ip++)
                    DoPanel(ip);
        }
    
        /// <summary>
        /// AVX2+FMA GEMV for <see cref="double"/>: 32-row panels (8 ymm accumulators of 4 doubles).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        internal static unsafe void GemvDouble(double* a, double* b, long bStride, int K, int M, double* ret)
        {
            const int MBLK = 512;
            const int MR = 32;
            var panels = (M + MBLK - 1) / MBLK;
    
            void DoPanel(int ip) {
                var iPanel = ip * MBLK;
                var iPanelEnd = Math.Min(iPanel + MBLK, M);
    
                var iMrEnd = iPanel + ((iPanelEnd - iPanel) / MR) * MR;
                for (var i0 = iPanel; i0 < iMrEnd; i0 += MR) {
                    var acc0 = Vector256<double>.Zero;
                    var acc1 = Vector256<double>.Zero;
                    var acc2 = Vector256<double>.Zero;
                    var acc3 = Vector256<double>.Zero;
                    var acc4 = Vector256<double>.Zero;
                    var acc5 = Vector256<double>.Zero;
                    var acc6 = Vector256<double>.Zero;
                    var acc7 = Vector256<double>.Zero;
                    for (var k = 0; k < K; k++) {
                        var bs = Avx.BroadcastScalarToVector256(b + k * bStride);
                        var pa = a + (long)k * M + i0;
                        acc0 = Fma.MultiplyAdd(bs, Avx.LoadVector256(pa), acc0);
                        acc1 = Fma.MultiplyAdd(bs, Avx.LoadVector256(pa + 4), acc1);
                        acc2 = Fma.MultiplyAdd(bs, Avx.LoadVector256(pa + 8), acc2);
                        acc3 = Fma.MultiplyAdd(bs, Avx.LoadVector256(pa + 12), acc3);
                        acc4 = Fma.MultiplyAdd(bs, Avx.LoadVector256(pa + 16), acc4);
                        acc5 = Fma.MultiplyAdd(bs, Avx.LoadVector256(pa + 20), acc5);
                        acc6 = Fma.MultiplyAdd(bs, Avx.LoadVector256(pa + 24), acc6);
                        acc7 = Fma.MultiplyAdd(bs, Avx.LoadVector256(pa + 28), acc7);
                    }
                    Avx.Store(ret + i0, acc0);
                    Avx.Store(ret + i0 + 4, acc1);
                    Avx.Store(ret + i0 + 8, acc2);
                    Avx.Store(ret + i0 + 12, acc3);
                    Avx.Store(ret + i0 + 16, acc4);
                    Avx.Store(ret + i0 + 20, acc5);
                    Avx.Store(ret + i0 + 24, acc6);
                    Avx.Store(ret + i0 + 28, acc7);
                }
    
                var i4End = iMrEnd + ((iPanelEnd - iMrEnd) / 4) * 4;
                for (var i0 = iMrEnd; i0 < i4End; i0 += 4) {
                    var acc = Vector256<double>.Zero;
                    for (var k = 0; k < K; k++)
                        acc = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(b + k * bStride), Avx.LoadVector256(a + (long)k * M + i0), acc);
                    Avx.Store(ret + i0, acc);
                }
    
                for (var i = i4End; i < iPanelEnd; i++) {
                    var sum = 0d;
                    for (var k = 0; k < K; k++)
                        sum += a[(long)k * M + i] * b[k * bStride];
                    ret[i] = sum;
                }
            }

            if (panels > 1 && (long)M * K >= MinimumGemmWorkForParallel)
                Parallel.For(0, panels, DoPanel);
            else
                for (var ip = 0; ip < panels; ip++)
                    DoPanel(ip);
        }
    
        /// <summary>
        /// Portable GEMV fallback using <see cref="Vector{T}"/>: single accumulation vector over
        /// a's contiguous columns scaled by broadcast b scalars.
        /// </summary>
        static unsafe void GemvGeneric(T* a, T* b, long bStride, int K, int M, T* ret)
        {
            for (var i = 0; i < M; i++)
                ret[i] = default;
            var vectorSize = Vector<T>.Count;
            var full = M - (M % vectorSize);
            for (var k = 0; k < K; k++) {
                var bv = new Vector<T>(b[k * bStride]);
                var pa = a + (long)k * M;
                for (var i = 0; i < full; i += vectorSize)
                    Vector.StoreUnsafe(Vector.LoadUnsafe(ref *(ret + i)) + Vector.LoadUnsafe(ref *(pa + i)) * bv, ref *(ret + i));
                for (var i = full; i < M; i++)
                    ret[i] += pa[i] * b[k * bStride];
            }
        }
    
        /// <summary>
        /// AVX2+FMA AXPY microkernel: 8 output columns accumulated in ymm registers, streamed
        /// over k against contiguous 8-row runs of <c>a</c>, inside 64-row panels (parallelised).
        /// <para>a: column-major M x K — column k at a[k * M]</para>
        /// <para>b: column-major K x N (contiguous B) or N x K (transposed B, strided scalar reads)</para>
        /// <para>ret: column-major M x N — ret[j * M + i]</para>
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        internal static unsafe void AxpyFloat(float* a, float* b, bool bTransposed, int K, int M, int N, int ldb, float* ret, float* bias = null, int lda = -1)
        {
            const int NB = 8;
            const int MBLK = 64;
            if (lda < 0) // T10: leading dimension of `a` (defaults to the exact M stride; the caller may pad it)
                lda = M;
            // Address of b's scalar for (k, j):  contiguous B: (j * ldb + k);  transposed B: (k * ldb + j)
            // Unified: b + (bTransposed ? j : j * ldb) + k * (bTransposed ? ldb : 1), columns spaced by (bTransposed ? 1 : ldb).
            var step = bTransposed ? 1 : ldb;
            var kStep = bTransposed ? ldb : 1;

            var panels = (M + MBLK - 1) / MBLK;
            void DoPanel(int ip) {
                var iPanel = ip * MBLK;
                var iPanelEnd = Math.Min(iPanel + MBLK, M);
                var nFull = N - (N % NB);
                var iAlignedEnd = iPanel + ((iPanelEnd - iPanel) / 8) * 8;

                // j-outer: the NB-column b tile stays L2-resident across all i-blocks of the panel.
                for (var jStart = 0; jStart < nFull; jStart += NB) {
                    for (var i0 = iPanel; i0 < iAlignedEnd; i0 += 8) {
                        var acc0 = Vector256<float>.Zero;
                        var acc1 = Vector256<float>.Zero;
                        var acc2 = Vector256<float>.Zero;
                        var acc3 = Vector256<float>.Zero;
                        var acc4 = Vector256<float>.Zero;
                        var acc5 = Vector256<float>.Zero;
                        var acc6 = Vector256<float>.Zero;
                        var acc7 = Vector256<float>.Zero;
                        var p0 = b + (long)(bTransposed ? jStart : jStart * (long)step);
                        for (var k = 0; k < K; k++) {
                            var aVec = Avx.LoadVector256(a + (long)k * lda + i0);
                            var p = p0 + (long)k * kStep;
                            acc0 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p), aVec, acc0);
                            acc1 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + step), aVec, acc1);
                            acc2 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 2L * step), aVec, acc2);
                            acc3 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 3L * step), aVec, acc3);
                            acc4 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 4L * step), aVec, acc4);
                            acc5 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 5L * step), aVec, acc5);
                            acc6 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 6L * step), aVec, acc6);
                            acc7 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 7L * step), aVec, acc7);
                        }
                        var pr = ret + (long)jStart * M + i0;
                        if (bias is not null) {
                            Avx.Store(pr, Avx.Add(acc0, Avx.BroadcastScalarToVector256(bias + jStart)));
                            Avx.Store(pr + M, Avx.Add(acc1, Avx.BroadcastScalarToVector256(bias + jStart + 1)));
                            Avx.Store(pr + 2L * M, Avx.Add(acc2, Avx.BroadcastScalarToVector256(bias + jStart + 2)));
                            Avx.Store(pr + 3L * M, Avx.Add(acc3, Avx.BroadcastScalarToVector256(bias + jStart + 3)));
                            Avx.Store(pr + 4L * M, Avx.Add(acc4, Avx.BroadcastScalarToVector256(bias + jStart + 4)));
                            Avx.Store(pr + 5L * M, Avx.Add(acc5, Avx.BroadcastScalarToVector256(bias + jStart + 5)));
                            Avx.Store(pr + 6L * M, Avx.Add(acc6, Avx.BroadcastScalarToVector256(bias + jStart + 6)));
                            Avx.Store(pr + 7L * M, Avx.Add(acc7, Avx.BroadcastScalarToVector256(bias + jStart + 7)));
                        }
                        else {
                            Avx.Store(pr, acc0);
                            Avx.Store(pr + M, acc1);
                            Avx.Store(pr + 2L * M, acc2);
                            Avx.Store(pr + 3L * M, acc3);
                            Avx.Store(pr + 4L * M, acc4);
                            Avx.Store(pr + 5L * M, acc5);
                            Avx.Store(pr + 6L * M, acc6);
                            Avx.Store(pr + 7L * M, acc7);
                        }
                    }
                }

                // Trailing columns (< NB): single-column AXPY over the aligned row blocks.
                for (var j2 = nFull; j2 < N; j2++) {
                    var start = b + (long)(bTransposed ? j2 : j2 * (long)ldb);
                    for (var i0 = iPanel; i0 < iAlignedEnd; i0 += 8) {
                        var acc = Vector256<float>.Zero;
                        for (var k = 0; k < K; k++)
                            acc = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(start + (long)k * kStep), Avx.LoadVector256(a + (long)k * lda + i0), acc);
                        if (bias is not null)
                            acc = Avx.Add(acc, Avx.BroadcastScalarToVector256(bias + j2));
                        Avx.Store(ret + (long)j2 * M + i0, acc);
                    }
                }

                // Trailing rows (< 8 in the panel): scalar dot products.
                for (var i = iAlignedEnd; i < iPanelEnd; i++) {
                    for (var j = 0; j < N; j++) {
                        var sum = 0f;
                        for (var k = 0; k < K; k++) {
                            var bs = bTransposed ? b[(long)k * ldb + j] : b[(long)j * ldb + k];
                            sum += a[(long)k * lda + i] * bs;
                        }
                        if (bias is not null)
                            sum += bias[j];
                        ret[(long)j * M + i] = sum;
                    }
                }
            }

            if (panels > 1 && (long)M * N * K >= MinimumGemmWorkForParallel)
                Parallel.For(0, panels, DoPanel);
            else
                for (var ip = 0; ip < panels; ip++)
                    DoPanel(ip);
        }

        /// <summary>
        /// Portable AXPY fallback using <see cref="Vector{T}"/>: one output column at a time,
        /// accumulating contiguous runs of <c>a</c> scaled by broadcast b scalars into a rented
        /// column buffer. Correct for any operand size; used when the AVX2 float path is
        /// unavailable.
        /// </summary>
        internal static unsafe void AxpyGeneric(T* a, T* b, bool bTransposed, int K, int M, int N, int ldb, T* ret, T* bias = null, int lda = -1)
        {
            if (lda < 0) // T10: leading dimension of `a` (defaults to the exact M stride; the caller may pad it)
                lda = M;
            void Column(int j) {
                using var temp = SpanOwner<T>.Allocate((int)M);
                var col = temp.Span;
                col.Clear();
                var vectorSize = Vector<T>.Count;
                var full = M - (M % vectorSize);
                ref var colRef = ref MemoryMarshal.GetReference(col);
                for (var k = 0; k < K; k++) {
                    var bs = bTransposed ? b[(long)k * ldb + j] : b[(long)j * ldb + k];
                    var bv = new Vector<T>(bs);
                    var pa = a + (long)k * lda;
                    for (var i = 0; i < full; i += vectorSize)
                        Vector.StoreUnsafe(Vector.LoadUnsafe(ref *(pa + i)) * bv + Vector.LoadUnsafe(ref colRef, (nuint)i), ref colRef, (nuint)i);
                    for (var i = full; i < M; i++)
                        col[i] += pa[i] * bs;
                }
                var pr = ret + (long)j * M;
                if (bias is not null) {
                    var biasValue = bias[j];
                    for (var i = 0; i < M; i++)
                        pr[i] = col[i] + biasValue;
                }
                else {
                    for (var i = 0; i < M; i++)
                        pr[i] = col[i];
                }
            }

            if (N > 1 && (long)M * N * K >= MinimumGemmWorkForParallel)
                Parallel.For(0, N, Column);
            else
                for (var j = 0; j < N; j++)
                    Column(j);
        }

        /// <summary>
        /// AVX2+FMA AXPY microkernel for <see cref="double"/> (T6): same shape as
        /// <see cref="AxpyFloat"/> with 8 output columns accumulated in ymm registers (4 doubles
        /// each), 4-wide row blocks inside 64-row panels (parallelised), j-outer for b-tile L2
        /// residency, and the same strided-B addressing for the transposed-<c>b</c> variant.
        /// <para>a: column-major M x K — column k at a[k * M]</para>
        /// <para>b: column-major K x N (contiguous B) or N x K (transposed B, strided scalar reads)</para>
        /// <para>ret: column-major M x N — ret[j * M + i]</para>
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        internal static unsafe void AxpyDouble(double* a, double* b, bool bTransposed, int K, int M, int N, int ldb, double* ret, double* bias = null, int lda = -1)
        {
            const int NB = 8;
            const int MBLK = 64;
            if (lda < 0) // T10: leading dimension of `a` (defaults to the exact M stride; the caller may pad it)
                lda = M;
            var step = bTransposed ? 1 : ldb;
            var kStep = bTransposed ? ldb : 1;

            var panels = (M + MBLK - 1) / MBLK;
            void DoPanel(int ip) {
                var iPanel = ip * MBLK;
                var iPanelEnd = Math.Min(iPanel + MBLK, M);
                var nFull = N - (N % NB);
                var iAlignedEnd = iPanel + ((iPanelEnd - iPanel) / 4) * 4;

                // j-outer: the NB-column b tile stays L2-resident across all i-blocks of the panel.
                for (var jStart = 0; jStart < nFull; jStart += NB) {
                    for (var i0 = iPanel; i0 < iAlignedEnd; i0 += 4) {
                        var acc0 = Vector256<double>.Zero;
                        var acc1 = Vector256<double>.Zero;
                        var acc2 = Vector256<double>.Zero;
                        var acc3 = Vector256<double>.Zero;
                        var acc4 = Vector256<double>.Zero;
                        var acc5 = Vector256<double>.Zero;
                        var acc6 = Vector256<double>.Zero;
                        var acc7 = Vector256<double>.Zero;
                        var p0 = b + (long)(bTransposed ? jStart : jStart * (long)step);
                        for (var k = 0; k < K; k++) {
                            var aVec = Avx.LoadVector256(a + (long)k * lda + i0);
                            var p = p0 + (long)k * kStep;
                            acc0 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p), aVec, acc0);
                            acc1 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + step), aVec, acc1);
                            acc2 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 2L * step), aVec, acc2);
                            acc3 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 3L * step), aVec, acc3);
                            acc4 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 4L * step), aVec, acc4);
                            acc5 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 5L * step), aVec, acc5);
                            acc6 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 6L * step), aVec, acc6);
                            acc7 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 7L * step), aVec, acc7);
                        }
                        var pr = ret + (long)jStart * M + i0;
                        if (bias is not null) {
                            Avx.Store(pr, Avx.Add(acc0, Avx.BroadcastScalarToVector256(bias + jStart)));
                            Avx.Store(pr + M, Avx.Add(acc1, Avx.BroadcastScalarToVector256(bias + jStart + 1)));
                            Avx.Store(pr + 2L * M, Avx.Add(acc2, Avx.BroadcastScalarToVector256(bias + jStart + 2)));
                            Avx.Store(pr + 3L * M, Avx.Add(acc3, Avx.BroadcastScalarToVector256(bias + jStart + 3)));
                            Avx.Store(pr + 4L * M, Avx.Add(acc4, Avx.BroadcastScalarToVector256(bias + jStart + 4)));
                            Avx.Store(pr + 5L * M, Avx.Add(acc5, Avx.BroadcastScalarToVector256(bias + jStart + 5)));
                            Avx.Store(pr + 6L * M, Avx.Add(acc6, Avx.BroadcastScalarToVector256(bias + jStart + 6)));
                            Avx.Store(pr + 7L * M, Avx.Add(acc7, Avx.BroadcastScalarToVector256(bias + jStart + 7)));
                        }
                        else {
                            Avx.Store(pr, acc0);
                            Avx.Store(pr + M, acc1);
                            Avx.Store(pr + 2L * M, acc2);
                            Avx.Store(pr + 3L * M, acc3);
                            Avx.Store(pr + 4L * M, acc4);
                            Avx.Store(pr + 5L * M, acc5);
                            Avx.Store(pr + 6L * M, acc6);
                            Avx.Store(pr + 7L * M, acc7);
                        }
                    }
                }

                // Trailing columns (< NB): single-column AXPY over the aligned row blocks.
                for (var j2 = nFull; j2 < N; j2++) {
                    var start = b + (long)(bTransposed ? j2 : j2 * (long)ldb);
                    for (var i0 = iPanel; i0 < iAlignedEnd; i0 += 4) {
                        var acc = Vector256<double>.Zero;
                        for (var k = 0; k < K; k++)
                            acc = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(start + (long)k * kStep), Avx.LoadVector256(a + (long)k * lda + i0), acc);
                        if (bias is not null)
                            acc = Avx.Add(acc, Avx.BroadcastScalarToVector256(bias + j2));
                        Avx.Store(ret + (long)j2 * M + i0, acc);
                    }
                }

                // Trailing rows (< 4 in the panel): scalar dot products.
                for (var i = iAlignedEnd; i < iPanelEnd; i++) {
                    for (var j = 0; j < N; j++) {
                        var sum = 0d;
                        for (var k = 0; k < K; k++) {
                            var bs = bTransposed ? b[(long)k * ldb + j] : b[(long)j * ldb + k];
                            sum += a[(long)k * lda + i] * bs;
                        }
                        if (bias is not null)
                            sum += bias[j];
                        ret[(long)j * M + i] = sum;
                    }
                }
            }

            if (panels > 1 && (long)M * N * K >= MinimumGemmWorkForParallel)
                Parallel.For(0, panels, DoPanel);
            else
                for (var ip = 0; ip < panels; ip++)
                    DoPanel(ip);
        }

        /// <summary>
        /// Blocked vectorized GEMM for any unmanaged floating point type T.
        /// <para>a: rows x size, row i at a[i * size]</para>
        /// <para>b: cols x size, row j at b[j * size]</para>
        /// <para>ret: column-major rows x cols, ret[j * rows + i] = sum_k a[i * size + k] * b[j * size + k]</para>
        /// </summary>
        /// <remarks>
        /// Uses a 4 x (2 * vectorSize) microkernel: a small block of a-rows and b-rows is
        /// accumulated in vector registers while k is streamed once, so the b tile stays in
        /// cache and each output row has its own independent FMA dependency chain.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        static unsafe void MatrixMultiplyTiled3(T* a, T* b, int size, uint rows, uint cols, T* ret)
        {
            const int MBlock = 4;
            var vectorSize = Vector<T>.Count;
            var nBlock = vectorSize * 2;
            var iBlocks = (int)((rows + MBlock - 1) / MBlock);
            var jBlocks = (int)((cols + nBlock - 1) / nBlock);
            var totalTasks = iBlocks * jBlocks;

            if (totalTasks > 1 && (long)rows * cols * size >= MinimumGemmWorkForParallel) {
                Parallel.For(0, totalTasks, task => {
                    var jb = task / iBlocks;
                    var ib = task - jb * iBlocks;
                    MultiplyBlock(a, b, ret, size, rows, cols, ib * MBlock, jb * nBlock, vectorSize);
                });
            }
            else {
                for (var jb = 0; jb < jBlocks; jb++)
                    for (var ib = 0; ib < iBlocks; ib++)
                        MultiplyBlock(a, b, ret, size, rows, cols, ib * MBlock, jb * nBlock, vectorSize);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static unsafe void MultiplyBlock(T* a, T* b, T* ret, int size, uint rows, uint cols, int i0, int j0, int vectorSize)
            {
                var iEnd = Math.Min(i0 + MBlock, (int)rows);
                var jEnd = Math.Min(j0 + vectorSize * 2, (int)cols);
                var mLen = iEnd - i0;
                var jLen = jEnd - j0;

                var a0 = a + (long)i0 * size;
                var a1 = a0 + size;
                var a2 = a1 + size;
                var a3 = a2 + size;
                var b0 = b + (long)j0 * size;

                if (jLen == vectorSize * 2) {
                    var acc0Lo = Vector<T>.Zero;
                    var acc0Hi = Vector<T>.Zero;
                    var acc1Lo = Vector<T>.Zero;
                    var acc1Hi = Vector<T>.Zero;
                    var acc2Lo = Vector<T>.Zero;
                    var acc2Hi = Vector<T>.Zero;
                    var acc3Lo = Vector<T>.Zero;
                    var acc3Hi = Vector<T>.Zero;

                    for (var k = 0; k < size; k++) {
                        var bVecLo = Vector.LoadUnsafe(ref *(b0 + k));
                        var bVecHi = Vector.LoadUnsafe(ref *(b0 + k + vectorSize));
                        if (mLen > 0) {
                            var av = a0[k];
                            acc0Lo += av * bVecLo;
                            acc0Hi += av * bVecHi;
                        }
                        if (mLen > 1) {
                            var av = a1[k];
                            acc1Lo += av * bVecLo;
                            acc1Hi += av * bVecHi;
                        }
                        if (mLen > 2) {
                            var av = a2[k];
                            acc2Lo += av * bVecLo;
                            acc2Hi += av * bVecHi;
                        }
                        if (mLen > 3) {
                            var av = a3[k];
                            acc3Lo += av * bVecLo;
                            acc3Hi += av * bVecHi;
                        }
                    }

                    var jPtr0 = ret + (long)j0 * rows + i0;
                    var jPtr1 = jPtr0 + 1;
                    var jPtr2 = jPtr1 + 1;
                    var jPtr3 = jPtr2 + 1;
                    for (var n = 0; n < vectorSize; n++) {
                        if (mLen > 0)
                            jPtr0[n] = acc0Lo[n];
                        if (mLen > 1)
                            jPtr1[n] = acc1Lo[n];
                        if (mLen > 2)
                            jPtr2[n] = acc2Lo[n];
                        if (mLen > 3)
                            jPtr3[n] = acc3Lo[n];
                        jPtr0 += rows;
                        jPtr1 += rows;
                        jPtr2 += rows;
                        jPtr3 += rows;
                    }
                    for (var n = 0; n < vectorSize; n++) {
                        if (mLen > 0)
                            jPtr0[n] = acc0Hi[n];
                        if (mLen > 1)
                            jPtr1[n] = acc1Hi[n];
                        if (mLen > 2)
                            jPtr2[n] = acc2Hi[n];
                        if (mLen > 3)
                            jPtr3[n] = acc3Hi[n];
                        jPtr0 += rows;
                        jPtr1 += rows;
                        jPtr2 += rows;
                        jPtr3 += rows;
                    }
                } else if (jLen == vectorSize) {
                    var acc0 = Vector<T>.Zero;
                    var acc1 = Vector<T>.Zero;
                    var acc2 = Vector<T>.Zero;
                    var acc3 = Vector<T>.Zero;

                    for (var k = 0; k < size; k++) {
                        var bVec = Vector.LoadUnsafe(ref *(b0 + k));
                        if (mLen > 0)
                            acc0 += a0[k] * bVec;
                        if (mLen > 1)
                            acc1 += a1[k] * bVec;
                        if (mLen > 2)
                            acc2 += a2[k] * bVec;
                        if (mLen > 3)
                            acc3 += a3[k] * bVec;
                    }

                    var jPtr0 = ret + (long)j0 * rows + i0;
                    var jPtr1 = jPtr0 + 1;
                    var jPtr2 = jPtr1 + 1;
                    var jPtr3 = jPtr2 + 1;
                    for (var n = 0; n < vectorSize; n++) {
                        if (mLen > 0)
                            jPtr0[n] = acc0[n];
                        if (mLen > 1)
                            jPtr1[n] = acc1[n];
                        if (mLen > 2)
                            jPtr2[n] = acc2[n];
                        if (mLen > 3)
                            jPtr3[n] = acc3[n];
                        jPtr0 += rows;
                        jPtr1 += rows;
                        jPtr2 += rows;
                        jPtr3 += rows;
                    }
                } else {
                    // Partial block: fall back to per-column dot products
                    for (var j = j0; j < jEnd; j++) {
                        var bCol = b + (long)j * size;
                        if (mLen > 0) {
                            var sum = default(T);
                            for (var k = 0; k < size; k++)
                                sum += a0[k] * bCol[k];
                            ret[(long)j * rows + i0] = sum;
                        }
                        if (mLen > 1) {
                            var sum = default(T);
                            for (var k = 0; k < size; k++)
                                sum += a1[k] * bCol[k];
                            ret[(long)j * rows + i0 + 1] = sum;
                        }
                        if (mLen > 2) {
                            var sum = default(T);
                            for (var k = 0; k < size; k++)
                                sum += a2[k] * bCol[k];
                            ret[(long)j * rows + i0 + 2] = sum;
                        }
                        if (mLen > 3) {
                            var sum = default(T);
                            for (var k = 0; k < size; k++)
                                sum += a3[k] * bCol[k];
                            ret[(long)j * rows + i0 + 3] = sum;
                        }
                    }
                }
            }
        }

        /// <inheritdoc />
        public override string ToString()
        {
            var preview = String.Join("|", Segment.Values.Take(Consts.DefaultPreviewSize));
            if (TotalSize > Consts.DefaultPreviewSize)
                preview += "|...";
            return $"Matrix (Rows: {RowCount}, Columns: {ColumnCount}) {preview}";
        }

        /// <inheritdoc />
        public IMatrix<T> Create(LinearAlgebraProvider<T> lap2) => lap2.CreateMatrix((IReadOnlyMatrix<T>)this);

        /// <inheritdoc />
        public override ReadOnlySpan<byte> DataAsBytes => ReadOnlyMatrix<T>.GetDataAsBytes(Segment, RowCount, ColumnCount);

        /// <inheritdoc />
        protected override IMatrix<T> Create(MemoryOwner<T> memory) => new MutableMatrix<T, LAP>(new ArrayPoolTensorSegment<T>(memory), RowCount, ColumnCount, Lap);

        /// <summary>
        /// AVX2+FMA blocked GEMM for single precision.
        /// a: M x K with row i at a[i * K], b: N x K with row j at b[j * K],
        /// ret: column-major M x N with ret[j * M + i] = dot(a[i], b[j]).
        /// </summary>
        /// <remarks>
        /// Uses a 4x4 microkernel with 2D blocking (64 x 32 outer tiles), so both the a and
        /// b tiles stay cache resident and the FMA dependency chains are independent per
        /// output row, allowing near-peak FMA throughput on AVX2+FMA hardware.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        static unsafe void MatrixMultiplyFloat(float* a, float* b, int K, int M, int N, float* ret)
        {
            const int I_BLOCK = 64;
            const int J_BLOCK = 32;
            var iBlocks = (M + I_BLOCK - 1) / I_BLOCK;
            var jBlocks = (N + J_BLOCK - 1) / J_BLOCK;
            var totalTasks = iBlocks * jBlocks;

            if (totalTasks > 1 && (long)M * N * K >= MinimumGemmWorkForParallel) {
                Parallel.For(0, totalTasks, task => {
                    var jb = task / iBlocks;
                    var ib = task - jb * iBlocks;
                    ProcessBlock(a, b, ret, K, M, N, ib * I_BLOCK, jb * J_BLOCK);
                });
            }
            else {
                for (var jb = 0; jb < jBlocks; jb++)
                    for (var ib = 0; ib < iBlocks; ib++)
                        ProcessBlock(a, b, ret, K, M, N, ib * I_BLOCK, jb * J_BLOCK);
            }

            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
            static unsafe void ProcessBlock(float* a, float* b, float* ret, int K, int M, int N, int i0, int j0)
            {
                var iEnd = Math.Min(i0 + I_BLOCK, M);
                var jEnd = Math.Min(j0 + J_BLOCK, N);

                for (var i = i0; i < iEnd; i += 4) {
                    var iLen = Math.Min(i + 4, iEnd) - i;
                    var ptrA0 = a + (long)i * K;
                    var ptrA1 = ptrA0 + K;
                    var ptrA2 = ptrA1 + K;
                    var ptrA3 = ptrA2 + K;

                    if (iLen == 4) {
                        for (var j = j0; j < jEnd; j += 4) {
                            var jLen = Math.Min(j + 4, jEnd) - j;
                            var ptrB0 = b + (long)j * K;
                            var ptrB1 = ptrB0 + K;
                            var ptrB2 = ptrB1 + K;
                            var ptrB3 = ptrB2 + K;

                            if (jLen == 4) {
                                var s00 = Vector256<float>.Zero;
                                var s01 = Vector256<float>.Zero;
                                var s02 = Vector256<float>.Zero;
                                var s03 = Vector256<float>.Zero;
                                var s10 = Vector256<float>.Zero;
                                var s11 = Vector256<float>.Zero;
                                var s12 = Vector256<float>.Zero;
                                var s13 = Vector256<float>.Zero;
                                var s20 = Vector256<float>.Zero;
                                var s21 = Vector256<float>.Zero;
                                var s22 = Vector256<float>.Zero;
                                var s23 = Vector256<float>.Zero;
                                var s30 = Vector256<float>.Zero;
                                var s31 = Vector256<float>.Zero;
                                var s32 = Vector256<float>.Zero;
                                var s33 = Vector256<float>.Zero;

                                var k = 0;
                                var kLimit = K - 7;
                                for (; k < kLimit; k += 8) {
                                    var a0v = Avx.LoadVector256(ptrA0 + k);
                                    var a1v = Avx.LoadVector256(ptrA1 + k);
                                    var a2v = Avx.LoadVector256(ptrA2 + k);
                                    var a3v = Avx.LoadVector256(ptrA3 + k);
                                    var b0v = Avx.LoadVector256(ptrB0 + k);
                                    var b1v = Avx.LoadVector256(ptrB1 + k);
                                    var b2v = Avx.LoadVector256(ptrB2 + k);
                                    var b3v = Avx.LoadVector256(ptrB3 + k);

                                    s00 = Fma.MultiplyAdd(a0v, b0v, s00);
                                    s01 = Fma.MultiplyAdd(a0v, b1v, s01);
                                    s02 = Fma.MultiplyAdd(a0v, b2v, s02);
                                    s03 = Fma.MultiplyAdd(a0v, b3v, s03);
                                    s10 = Fma.MultiplyAdd(a1v, b0v, s10);
                                    s11 = Fma.MultiplyAdd(a1v, b1v, s11);
                                    s12 = Fma.MultiplyAdd(a1v, b2v, s12);
                                    s13 = Fma.MultiplyAdd(a1v, b3v, s13);
                                    s20 = Fma.MultiplyAdd(a2v, b0v, s20);
                                    s21 = Fma.MultiplyAdd(a2v, b1v, s21);
                                    s22 = Fma.MultiplyAdd(a2v, b2v, s22);
                                    s23 = Fma.MultiplyAdd(a2v, b3v, s23);
                                    s30 = Fma.MultiplyAdd(a3v, b0v, s30);
                                    s31 = Fma.MultiplyAdd(a3v, b1v, s31);
                                    s32 = Fma.MultiplyAdd(a3v, b2v, s32);
                                    s33 = Fma.MultiplyAdd(a3v, b3v, s33);
                                }
                                var sum00 = HorizontalAdd(s00);
                                var sum01 = HorizontalAdd(s01);
                                var sum02 = HorizontalAdd(s02);
                                var sum03 = HorizontalAdd(s03);
                                var sum10 = HorizontalAdd(s10);
                                var sum11 = HorizontalAdd(s11);
                                var sum12 = HorizontalAdd(s12);
                                var sum13 = HorizontalAdd(s13);
                                var sum20 = HorizontalAdd(s20);
                                var sum21 = HorizontalAdd(s21);
                                var sum22 = HorizontalAdd(s22);
                                var sum23 = HorizontalAdd(s23);
                                var sum30 = HorizontalAdd(s30);
                                var sum31 = HorizontalAdd(s31);
                                var sum32 = HorizontalAdd(s32);
                                var sum33 = HorizontalAdd(s33);

                                for (; k < K; k++) {
                                    var a0k = ptrA0[k];
                                    var a1k = ptrA1[k];
                                    var a2k = ptrA2[k];
                                    var a3k = ptrA3[k];
                                    var b0k = ptrB0[k];
                                    var b1k = ptrB1[k];
                                    var b2k = ptrB2[k];
                                    var b3k = ptrB3[k];
                                    sum00 += a0k * b0k;
                                    sum01 += a0k * b1k;
                                    sum02 += a0k * b2k;
                                    sum03 += a0k * b3k;
                                    sum10 += a1k * b0k;
                                    sum11 += a1k * b1k;
                                    sum12 += a1k * b2k;
                                    sum13 += a1k * b3k;
                                    sum20 += a2k * b0k;
                                    sum21 += a2k * b1k;
                                    sum22 += a2k * b2k;
                                    sum23 += a2k * b3k;
                                    sum30 += a3k * b0k;
                                    sum31 += a3k * b1k;
                                    sum32 += a3k * b2k;
                                    sum33 += a3k * b3k;
                                }

                                var ret0 = ret + (long)j * M + i;
                                var ret1 = ret0 + M;
                                var ret2 = ret1 + M;
                                var ret3 = ret2 + M;
                                ret0[0] = sum00;
                                ret0[1] = sum10;
                                ret0[2] = sum20;
                                ret0[3] = sum30;
                                ret1[0] = sum01;
                                ret1[1] = sum11;
                                ret1[2] = sum21;
                                ret1[3] = sum31;
                                ret2[0] = sum02;
                                ret2[1] = sum12;
                                ret2[2] = sum22;
                                ret2[3] = sum32;
                                ret3[0] = sum03;
                                ret3[1] = sum13;
                                ret3[2] = sum23;
                                ret3[3] = sum33;
                            }
                            else {
                                for (var jj = 0; jj < jLen; jj++) {
                                    var ptrB = ptrB0 + jj * K;
                                    var sum0 = 0f;
                                    var sum1 = 0f;
                                    var sum2 = 0f;
                                    var sum3 = 0f;
                                    for (var k = 0; k < K; k++) {
                                        var bv = ptrB[k];
                                        sum0 += ptrA0[k] * bv;
                                        sum1 += ptrA1[k] * bv;
                                        sum2 += ptrA2[k] * bv;
                                        sum3 += ptrA3[k] * bv;
                                    }
                                    var ret0 = ret + (long)(j + jj) * M + i;
                                    ret0[0] = sum0;
                                    ret0[1] = sum1;
                                    ret0[2] = sum2;
                                    ret0[3] = sum3;
                                }
                            }
                        }
                    }
                    else {
                        // Trailing rows: dot products over the full j range
                        for (var j = j0; j < jEnd; j++) {
                            var ptrB = b + (long)j * K;
                            var ret0 = ret + (long)j * M + i;
                            for (var ii = 0; ii < iLen; ii++) {
                                var ptrA = ptrA0 + ii * K;
                                var sum = 0f;
                                for (var k = 0; k < K; k++)
                                    sum += ptrA[k] * ptrB[k];
                                ret0[ii] = sum;
                            }
                        }
                    }
                }
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static float HorizontalAdd(Vector256<float> v)
            {
                var vLow = v.GetLower();
                var vHigh = Avx.ExtractVector128(v, 1);
                var v128 = Sse.Add(vLow, vHigh);
                v128 = Sse3.HorizontalAdd(v128, v128);
                v128 = Sse3.HorizontalAdd(v128, v128);
                return v128.ToScalar();
            }
        }
    }
}
