using System;
using System.Linq;
using System.Runtime.Intrinsics.X86;
using BrightData.Helper;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    [Collection("Cuda")]
    public class MatrixTests : CudaBase
    {
        [Fact]
        public void Simple()
        {
            using var matrix = _cpu.CreateMatrix(2, 2, false);
            matrix[0, 0] = 1;
            matrix[1, 0] = 2;
            matrix[0, 1] = 3;
            matrix[1, 1] = 4;
            var array = matrix.Segment.ToNewArray();
            array.Should().BeEquivalentTo([1, 2, 3, 4]);

            matrix.GetColumn(0).ToArray().Should().BeEquivalentTo([1, 2]);
            matrix.GetColumn(1).ToArray().Should().BeEquivalentTo([3, 4]);
            matrix.GetRow(0).ToArray().Should().BeEquivalentTo([1, 3]);
            matrix.GetRow(1).ToArray().Should().BeEquivalentTo([2, 4]);
        }

        [Fact]
        public void SimpleTranspose()
        {
            using var matrix = _cpu.CreateMatrix(2, 2, false);
            matrix[0, 0] = 1;
            matrix[1, 0] = 2;
            matrix[0, 1] = 3;
            matrix[1, 1] = 4;

            using var transpose = matrix.Transpose();
            transpose.Segment.ToNewArray().Should().BeEquivalentTo([1, 3, 2, 4]);
        }

        [Fact]
        public void SimpleTranspose2()
        {
            using var matrix = _cpu.CreateMatrix(2, 3, false);
            matrix[0, 0] = 1;
            matrix[1, 0] = 2;
            matrix[0, 1] = 3;
            matrix[1, 1] = 4;
            matrix[0, 2] = 5;
            matrix[1, 2] = 6;

            using var transpose = matrix.Transpose();
            transpose.Segment.ToNewArray().Should().BeEquivalentTo([1, 3, 5, 2, 4, 6]);
        }

        [Fact]
        public void Multiply2X2()
        {
            using var matrix = _cpu.CreateMatrix(2, 2, false);
            matrix[0, 0] = 1;
            matrix[1, 0] = 2;
            matrix[0, 1] = 3;
            matrix[1, 1] = 4;
            using var matrix2 = matrix.Clone();

            using var multiplied = matrix.Multiply(matrix2);
            multiplied.Segment.ToNewArray().Should().BeEquivalentTo([7, 10, 15, 22]);
        }

        [Fact]
        public void Multiply3X2()
        {
            var index = 1;
            using var matrix = _cpu.CreateMatrix(3, 2, (i, j) => index++);
            using var matrix2 = matrix.Transpose();

            using var multiplied = matrix.Multiply(matrix2);
            multiplied.Segment.ToNewArray().Should().BeEquivalentTo([17, 22, 27, 22, 29, 36, 27, 36, 45]);
        }

        static IMatrix<float> Apply(LinearAlgebraProvider<float> lap, IMatrix<float> a, IMatrix<float> b, Func<IMatrix<float>, IMatrix<float>, IMatrix<float>> func)
        {
            using var otherA = lap.CreateMatrix(a);
            using var otherB = lap.CreateMatrix(b);
            return func(otherA, otherB);
        }

        static IMatrix<float> Apply(LinearAlgebraProvider<float> lap, IMatrix<float> a, IMatrix<float> b, Action<IMatrix<float>, IMatrix<float>> func)
        {
            var otherA = lap.CreateMatrix(a);
            using var otherB = lap.CreateMatrix(b);
            func(otherA, otherB);
            return otherA;
        }

        static IMatrix<float> Apply(LinearAlgebraProvider<float> lap, IMatrix<float> a, IVector<float> b, Action<IMatrix<float>, IVector<float>> func)
        {
            var otherA = lap.CreateMatrix(a);
            using var otherB = lap.CreateVector(b);
            func(otherA, otherB);
            return otherA;
        }

        static IMatrix<float> Apply(LinearAlgebraProvider<float> lap, IMatrix<float> a, Func<IMatrix<float>, IMatrix<float>> func)
        {
            using var otherA = lap.CreateMatrix(a);
            var otherB = func(otherA);
            return otherB;
        }

        static IMatrix<float> Apply(LinearAlgebraProvider<float> lap, IMatrix<float> a, Action<IMatrix<float>> func)
        {
            var otherA = lap.CreateMatrix(a);
            func(otherA);
            return otherA;
        }

        static T Apply<T>(LinearAlgebraProvider<float> lap, IMatrix<float> a, Func<IMatrix<float>, T> func)
        {
            using var otherA = lap.CreateMatrix(a);
            var otherRow = func(otherA);
            return otherRow;
        }

        void CheckMatrixMultiplication(uint rowsA, uint columnsARowsB, uint columnsB)
        {
            var rand = new Random(1);
            var index = 1;
            using var a = _cpu.CreateMatrix(rowsA, columnsARowsB, (_, _) => index++/*rand.NextSingle()*/);
            using var b = _cpu.CreateMatrix(columnsARowsB, columnsB, (_, _) => index++/*rand.NextSingle()*/);
            using var cpu = a.Multiply(b);
            using var gpu = Apply(_cuda, a, b, (a, b) => a.Multiply(b));
            using var mkl = Apply(_mkl, a, b, (a, b) => a.Multiply(b));
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void TestMatrixCreationFromRows()
        {
            var values = new[] {
                Enumerable.Range(0, 10).Select(v => (float)v).ToArray(),
                Enumerable.Range(0, 10).Select(v => (float)v * 2).ToArray(),
                Enumerable.Range(0, 10).Select(v => (float)v * 3).ToArray(),
            };
            var cpuRowList = values.Select(v => _cpu.CreateVector(v)).ToArray();
            using var cpu = _cpu.CreateMatrixFromRows(cpuRowList);
            cpuRowList.DisposeAll();

            var gpuRowList = values.Select(v => _cuda.CreateVector(v)).ToArray();
            using var gpu = _cuda.CreateMatrixFromRows(gpuRowList);
            gpuRowList.DisposeAll();

            var mklRowList = values.Select(v => _mkl.CreateVector(v)).ToArray();
            using var mkl = _mkl.CreateMatrixFromRows(mklRowList);
            gpuRowList.DisposeAll();

            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void TestMatrixCreationFromColumns()
        {
            var values = new[] {
                Enumerable.Range(0, 10).Select(v => (float)v).ToArray(),
                Enumerable.Range(0, 10).Select(v => (float)v * 2).ToArray(),
                Enumerable.Range(0, 10).Select(v => (float)v * 3).ToArray(),
            };
            var cpuRowList = values.Select(v => _cpu.CreateVector(v)).ToArray();
            var cpu = _cpu.CreateMatrixFromColumns(cpuRowList);
            cpuRowList.DisposeAll();

            var gpuRowList = values.Select(v => _cuda.CreateVector(v)).ToArray();
            using var gpu = _cuda.CreateMatrixFromColumns(gpuRowList);
            gpuRowList.DisposeAll();

            var mklRowList = values.Select(v => _mkl.CreateVector(v)).ToArray();
            using var mkl = _mkl.CreateMatrixFromColumns(mklRowList);
            mklRowList.DisposeAll();

            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixMultiplication()
        {
            CheckMatrixMultiplication(5, 2, 5);
        }

        [Fact]
        public void MatrixMultiplication2()
        {
            CheckMatrixMultiplication(500, 200, 500);
        }

        [Fact]
        public void MatrixMultiplication3()
        {
            CheckMatrixMultiplication(5, 5, 5);
        }

        [Fact]
        public void MatrixMultiplication4()
        {
            CheckMatrixMultiplication(5, 10, 5);
        }

        [Fact]
        public void MatrixMultiplication5()
        {
            CheckMatrixMultiplication(5, 10, 2);
        }

        [Fact]
        public void MatrixMultiplication6()
        {
            CheckMatrixMultiplication(50, 10, 2);
        }

        [Fact]
        public void MatrixMultiplication7()
        {
            CheckMatrixMultiplication(2, 10, 20);
        }

        [Fact]
        public void MatrixMultiplication8()
        {
            CheckMatrixMultiplication(20, 1, 19);
        }

        void Transpose(uint rows, uint columns)
        {
            var index = 1;
            using var a = _cpu.CreateMatrix(rows, columns, (j, k) => index++);
            using var cpu = a.Transpose();
            using var gpu = Apply(_cuda, a, a => a.Transpose());
            using var mkl = Apply(_mkl, a, a => a.Transpose());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixTranspose()
        {
            Transpose(2, 5);
        }

        [Fact]
        public void MatrixTranspose2()
        {
            Transpose(5, 2);
        }

        [Fact]
        public void MatrixTranspose3()
        {
            Transpose(500, 2);
        }

        [Fact]
        public void MatrixTranspose4()
        {
            Transpose(2, 500);
        }

        [Fact]
        public void MatrixTranspose5()
        {
            Transpose(20, 20);
        }

        [Fact]
        public void MatrixTranspose6()
        {
            Transpose(500, 500);
        }

        // ===== Differential tests for the AXPY (no-transpose) multiply dispatch =====

        void AXPYMultiplyAgainstReference(uint rows, uint inner, uint cols)
        {
            using var a = _cpu.CreateMatrix(rows, inner, (i, k) => (float)(((i * 31 + k * 17) % 23) - 11) * 0.25f);
            using var b = _cpu.CreateMatrix(inner, cols, (k, j) => (float)(((k * 13 + j * 7) % 19) - 9) * 0.125f);
            using var ret = a.Multiply(b);

            ret.RowCount.Should().Be(rows);
            ret.ColumnCount.Should().Be(cols);
            for (var i = 0u; i < rows; i++)
                for (var j = 0u; j < cols; j++) {
                    float expected = 0;
                    for (var k = 0u; k < inner; k++)
                        expected += a[i, k] * b[k, j];
                    ret[i, j].Should().BeApproximately(expected, 1e-3f, $"[{i},{j}] of {rows}x{inner} * {inner}x{cols}");
                }
        }

        void TransposeAndMultiplyAgainstReference(uint rows, uint kRows, uint cols)
        {
            // a: rows x cols (contracted on cols) ; b: kRows x cols (transposed) => result rows x kRows
            using var a = _cpu.CreateMatrix(rows, cols, (i, k) => (float)(((i * 29 + k * 11) % 21) - 10) * 0.25f);
            using var b = _cpu.CreateMatrix(kRows, cols, (j, k) => (float)(((j * 9 + k * 19) % 17) - 8) * 0.125f);
            using var ret = a.TransposeAndMultiply(b);

            ret.RowCount.Should().Be(rows);
            ret.ColumnCount.Should().Be(kRows);
            for (var i = 0u; i < rows; i++)
                for (var j = 0u; j < kRows; j++) {
                    float expected = 0;
                    for (var k = 0u; k < cols; k++)
                        expected += a[i, k] * b[j, k];
                    ret[i, j].Should().BeApproximately(expected, 1e-3f, $"[{i},{j}] of {rows}x{cols} * ({kRows}x{cols})T");
                }
        }

        [Theory]
        [InlineData(2, 3, 4)]      // tiny
        [InlineData(8, 8, 8)]      // exact vector/tile
        [InlineData(8, 8, 3)]      // N < 8 (fewer columns than NB)
        [InlineData(3, 7, 2)]      // all tails
        [InlineData(17, 33, 9)]    // row + col tails
        [InlineData(33, 17, 65)]   // several panels
        [InlineData(64, 256, 64)]  // exact panel width
        [InlineData(256, 512, 256)] // large, AXPY dispatch
        [InlineData(512, 512, 512)] // large square
        public void AXPYMultiplyShapes(uint rows, uint inner, uint cols) => AXPYMultiplyAgainstReference(rows, inner, cols);

        [Theory]
        [InlineData(2, 4, 3)]
        [InlineData(8, 8, 8)]
        [InlineData(8, 3, 8)]
        [InlineData(3, 2, 7)]
        [InlineData(17, 9, 33)]
        [InlineData(65, 65, 65)]
        [InlineData(512, 256, 512)]
        public void TransposeAndMultiplyShapes(uint rows, uint kRows, uint cols) => TransposeAndMultiplyAgainstReference(rows, kRows, cols);

        // ===== Phase 5 (T10): padded-lda path for M % 1024 == 0 =====

        // Scalar references stay cheap by keeping inner*cols small while M hits the padding gate.
        [Theory]
        [InlineData(1024, 4, 8)]    // gate fires (M % 1024 == 0), N < NB
        [InlineData(1024, 16, 16)]  // gate fires, NB block + aligned rows
        [InlineData(1024, 8, 64)]   // gate fires, multiple NB blocks
        [InlineData(1024, 33, 4)]   // gate fires, odd inner
        [InlineData(2048, 1, 16)]   // gate fires at M = 2048
        [InlineData(2048, 2, 64)]
        [InlineData(1000, 16, 16)]  // gate does NOT fire (nearby non-multiple)
        [InlineData(1024, 16, 17)]  // gate fires, trailing column
        public void PaddedLdaMultiplyShapes(uint rows, uint inner, uint cols) => AXPYMultiplyAgainstReference(rows, inner, cols);

        [Theory]
        [InlineData(1024, 4, 16)]   // strided-B orientation with padded a
        [InlineData(2048, 16, 4)]
        public void PaddedLdaTransposeAndMultiplyShapes(uint rows, uint kRows, uint cols) => TransposeAndMultiplyAgainstReference(rows, kRows, cols);

        [Fact]
        public void PaddedLdaDoubleMultiply()
        {
            // double instantiation through the same padded path
            const uint rows = 1024, inner = 4, cols = 8;
            using var lap = new LinearAlgebraProvider<double>(_context);
            using var a = lap.CreateMatrix(rows, inner, (i, k) => ((int)((i * 31 + k * 17) % 23) - 11) * 0.25);
            using var b = lap.CreateMatrix(inner, cols, (k, j) => ((int)((k * 13 + j * 7) % 19) - 9) * 0.125);
            using var ret = a.Multiply(b);
            for (var i = 0u; i < rows; i++)
                for (var j = 0u; j < cols; j++) {
                    double expected = 0;
                    for (var k = 0u; k < inner; k++)
                        expected += a[i, k] * b[k, j];
                    ret[i, j].Should().BeApproximately(expected, 1e-8, $"padded double [{i},{j}]");
                }
        }

        [Fact]
        public void PaddedLdaMultiplyWithBias()
        {
            // fused-bias epilogue through the padded path
            const uint rows = 1024, inner = 4, cols = 8;
            using var a = _cpu.CreateMatrix(rows, inner, (i, k) => (float)(((i * 31 + k * 17) % 23) - 11) * 0.25f);
            using var b = _cpu.CreateMatrix(inner, cols, (k, j) => (float)(((k * 13 + j * 7) % 19) - 9) * 0.125f);
            using var bias = _cpu.CreateVector(cols, j => (float)(((j * 23 + 5) % 13) - 6) * 0.5f);
            using var ret = a.MultiplyWithBias(b, bias.Segment);
            for (var i = 0u; i < rows; i++)
                for (var j = 0u; j < cols; j++) {
                    float expected = bias[j];
                    for (var k = 0u; k < inner; k++)
                        expected += a[i, k] * b[k, j];
                    ret[i, j].Should().BeApproximately(expected, 1e-3f, $"padded bias [{i},{j}]");
                }
        }

        // ===== Phase 2 (T6): double AVX2+Fma AXPY instantiation =====

        static double AxpyValue(int i, int j) => (((i * 31 + j * 17) % 23) - 11) * 0.125;

        /// <summary>
        /// Differential test for the double AXPY kernel pair: the AVX2+Fma instantiation must
        /// match the portable <c>Vector<T></c> fallback (and a scalar reference) on a battery
        /// of shapes and both B orientations. Skipped on non-AVX2 hardware, where production
        /// already routes to the generic path.
        /// </summary>
        unsafe void AxpyDoubleKernelAgainstGeneric(uint m, uint k, uint n, bool bTransposed)
        {
            if (!Avx2.IsSupported || !Fma.IsSupported)
                return;

            // a: column-major m x k — a[col * m + row] == a[row, col]
            var a = new double[m * k];
            for (var col = 0u; col < k; col++)
                for (var row = 0u; row < m; row++)
                    a[col * m + row] = AxpyValue((int)row, (int)col);

            // effective b is k x n: contiguous => stored k x n; transposed => stored n x k (bᵀ)
            var ldb = bTransposed ? (int)n : (int)k;
            var b = new double[ldb * (bTransposed ? (int)k : (int)n)];
            if (bTransposed) {
                for (var col = 0u; col < k; col++)
                    for (var row = 0u; row < n; row++)
                        b[col * n + row] = AxpyValue((int)row, (int)col);
            }
            else {
                for (var col = 0u; col < n; col++)
                    for (var row = 0u; row < k; row++)
                        b[col * k + row] = AxpyValue((int)row, (int)col);
            }

            var retAvx = new double[m * n];
            var retGeneric = new double[m * n];
            fixed (double* aP = a)
            fixed (double* bP = b)
            fixed (double* avxP = retAvx)
            fixed (double* genP = retGeneric) {
                MutableMatrix<double, LinearAlgebraProvider<double>>.AxpyDouble(aP, bP, bTransposed, (int)k, (int)m, (int)n, ldb, avxP);
                MutableMatrix<double, LinearAlgebraProvider<double>>.AxpyGeneric(aP, bP, bTransposed, (int)k, (int)m, (int)n, ldb, genP);
            }

            for (var j = 0u; j < n; j++)
                for (var i = 0u; i < m; i++) {
                    double expected = 0;
                    for (var q = 0u; q < k; q++)
                        expected += AxpyValue((int)i, (int)q) * (bTransposed ? AxpyValue((int)j, (int)q) : AxpyValue((int)q, (int)j));
                    var idx = (int)(j * m + i);
                    var tag = $"of {m}x{k} * {(bTransposed ? $"({n}x{k})T" : $"{k}x{n}")}";
                    retAvx[idx].Should().BeApproximately(expected, 1e-8, $"AVX double [{i},{j}] {tag}");
                    retGeneric[idx].Should().BeApproximately(expected, 1e-8, $"generic double [{i},{j}] {tag}");
                }
        }

        [Theory]
        [InlineData(2, 3, 4, false)]
        [InlineData(2, 3, 4, true)]
        [InlineData(8, 8, 8, false)]
        [InlineData(8, 8, 8, true)]
        [InlineData(8, 8, 3, false)]   // N < NB
        [InlineData(8, 8, 3, true)]
        [InlineData(3, 7, 2, false)]   // all tails
        [InlineData(3, 7, 2, true)]
        [InlineData(17, 33, 9, false)] // row + column tails
        [InlineData(17, 33, 9, true)]
        [InlineData(65, 17, 65, false)]// several panels
        [InlineData(65, 17, 65, true)]
        [InlineData(64, 64, 64, false)]// exact panel
        [InlineData(129, 129, 129, false)]
        [InlineData(129, 129, 129, true)]
        [InlineData(256, 64, 33, false)]
        [InlineData(33, 256, 65, true)]
        public void AxpyDoubleKernelMatchesGeneric(uint m, uint k, uint n, bool bTransposed) => AxpyDoubleKernelAgainstGeneric(m, k, n, bTransposed);

        void DoubleMultiplyAgainstReference(uint rows, uint inner, uint cols)
        {
            using var lap = new LinearAlgebraProvider<double>(_context);
            using var a = lap.CreateMatrix(rows, inner, (i, k) => ((int)((i * 31 + k * 17) % 23) - 11) * 0.25);
            using var b = lap.CreateMatrix(inner, cols, (k, j) => ((int)((k * 13 + j * 7) % 19) - 9) * 0.125);
            using var ret = a.Multiply(b);

            ret.RowCount.Should().Be(rows);
            ret.ColumnCount.Should().Be(cols);
            for (var i = 0u; i < rows; i++)
                for (var j = 0u; j < cols; j++) {
                    double expected = 0;
                    for (var k = 0u; k < inner; k++)
                        expected += a[i, k] * b[k, j];
                    ret[i, j].Should().BeApproximately(expected, 1e-8, $"double [{i},{j}] of {rows}x{inner} * {inner}x{cols}");
                }
        }

        [Theory]
        [InlineData(2, 3, 4)]
        [InlineData(8, 8, 3)]
        [InlineData(3, 7, 2)]
        [InlineData(17, 33, 9)]
        [InlineData(65, 17, 65)]
        [InlineData(257, 129, 65)]
        [InlineData(320, 64, 320)]
        [InlineData(512, 512, 512)]
        public void DoubleMultiplyShapes(uint rows, uint inner, uint cols) => DoubleMultiplyAgainstReference(rows, inner, cols);

        void DoubleTransposeAndMultiplyAgainstReference(uint rows, uint kRows, uint cols)
        {
            using var lap = new LinearAlgebraProvider<double>(_context);
            using var a = lap.CreateMatrix(rows, cols, (i, k) => ((int)((i * 29 + k * 11) % 21) - 10) * 0.25);
            using var b = lap.CreateMatrix(kRows, cols, (j, k) => ((int)((j * 9 + k * 19) % 17) - 8) * 0.125);
            using var ret = a.TransposeAndMultiply(b);

            ret.RowCount.Should().Be(rows);
            ret.ColumnCount.Should().Be(kRows);
            for (var i = 0u; i < rows; i++)
                for (var j = 0u; j < kRows; j++) {
                    double expected = 0;
                    for (var k = 0u; k < cols; k++)
                        expected += a[i, k] * b[j, k];
                    ret[i, j].Should().BeApproximately(expected, 1e-8, $"double [{i},{j}] of {rows}x{cols} * ({kRows}x{cols})T");
                }
        }

        [Theory]
        [InlineData(2, 4, 3)]
        [InlineData(8, 3, 8)]
        [InlineData(17, 9, 33)]
        [InlineData(65, 65, 65)]
        [InlineData(129, 65, 129)]
        public void DoubleTransposeAndMultiplyShapes(uint rows, uint kRows, uint cols) => DoubleTransposeAndMultiplyAgainstReference(rows, kRows, cols);

        // ===== Phase 2 (T3): GEMV fast path (N == 1), both orientations =====

        void GEMVMultiplyAgainstReference(uint rows, uint inner)
        {
            using var a = _cpu.CreateMatrix(rows, inner, (i, k) => (float)(((i * 31 + k * 17) % 23) - 11) * 0.25f);
            using var b = _cpu.CreateMatrix(inner, 1u, (k, j) => (float)(((k * 13 + j * 7) % 19) - 9) * 0.125f);
            using var ret = a.Multiply(b);

            ret.RowCount.Should().Be(rows);
            ret.ColumnCount.Should().Be(1);
            var tolerance = Math.Max(1e-3f, inner * 1e-6f);
            for (var i = 0u; i < rows; i++) {
                float expected = 0;
                for (var k = 0u; k < inner; k++)
                    expected += a[i, k] * b[k, 0];
                ret[i, 0u].Should().BeApproximately(expected, tolerance, $"GEMV [{i}] of {rows}x{inner} * {inner}x1");
            }
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(3, 7)]
        [InlineData(8, 8)]
        [InlineData(9, 7)]
        [InlineData(3, 9)]
        [InlineData(63, 65)]
        [InlineData(64, 64)]
        [InlineData(65, 63)]
        [InlineData(512, 511)]
        [InlineData(1024, 1024)]
        [InlineData(2048, 3)]
        [InlineData(1000, 33)]
        public void GEMVMultiplyShapes(uint rows, uint inner) => GEMVMultiplyAgainstReference(rows, inner);

        void GEMVTransposeAndMultiplyAgainstReference(uint rows, uint inner)
        {
            using var a = _cpu.CreateMatrix(rows, inner, (i, k) => (float)(((i * 31 + k * 17) % 23) - 11) * 0.25f);
            using var b = _cpu.CreateMatrix(1u, inner, (j, k) => (float)(((k * 13 + j * 7) % 19) - 9) * 0.125f);
            using var ret = a.TransposeAndMultiply(b);

            ret.RowCount.Should().Be(rows);
            ret.ColumnCount.Should().Be(1);
            var tolerance = Math.Max(1e-3f, inner * 1e-6f);
            for (var i = 0u; i < rows; i++) {
                float expected = 0;
                for (var k = 0u; k < inner; k++)
                    expected += a[i, k] * b[0, k];
                ret[i, 0u].Should().BeApproximately(expected, tolerance, $"GEMV-T [{i}] of {rows}x{inner} * (1x{inner})T");
            }
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(3, 7)]
        [InlineData(8, 8)]
        [InlineData(65, 65)]
        [InlineData(511, 512)]
        [InlineData(1024, 1024)]
        [InlineData(2048, 3)]
        public void GEMVTransposeAndMultiplyShapes(uint rows, uint inner) => GEMVTransposeAndMultiplyAgainstReference(rows, inner);

        [Theory]
        [InlineData(9, 7)]
        [InlineData(64, 64)]
        [InlineData(2048, 1024)]
        public void GEMVMultiplyShapesDouble(uint rows, uint inner)
        {
            using var lap = new LinearAlgebraProvider<double>(_context);
            using var a = lap.CreateMatrix(rows, inner, (i, k) => ((int)((i * 31 + k * 17) % 23) - 11) * 0.25);
            using var b = lap.CreateMatrix(inner, 1u, (k, j) => ((int)((k * 13 + j * 7) % 19) - 9) * 0.125);
            using var ret = a.Multiply(b);

            ret.RowCount.Should().Be(rows);
            ret.ColumnCount.Should().Be(1);
            for (var i = 0u; i < rows; i++) {
                double expected = 0;
                for (var k = 0u; k < inner; k++)
                    expected += a[i, k] * b[k, 0];
                ret[i, 0u].Should().BeApproximately(expected, 1e-8, $"double GEMV [{i}] of {rows}x{inner} * {inner}x1");
            }
        }

        [Fact]
        public void GEMVViaVectorOverload()
        {
            const uint rows = 33, inner = 17;
            using var a = _cpu.CreateMatrix(rows, inner, (i, k) => (float)(((i * 31 + k * 17) % 23) - 11) * 0.25f);
            using var v = _cpu.CreateVector(inner, q => (float)(((q * 13) % 19) - 9) * 0.125f);
            using var ret = a.Multiply(v);

            ret.Size.Should().Be(rows);
            for (var i = 0u; i < rows; i++) {
                float expected = 0;
                for (var k = 0u; k < inner; k++)
                    expected += a[i, k] * v[k];
                ret[i].Should().BeApproximately(expected, 1e-3f, $"GEMV vector [{i}]");
            }
        }

        [Fact]
        public void GEMVViaVectorOverloadDouble()
        {
            const uint rows = 200, inner = 100;
            using var lap = new LinearAlgebraProvider<double>(_context);
            using var a = lap.CreateMatrix(rows, inner, (i, k) => ((int)((i * 31 + k * 17) % 23) - 11) * 0.25);
            using var v = lap.CreateVector(inner, q => ((int)((q * 13) % 19) - 9) * 0.125);
            using var ret = a.Multiply(v);

            ret.Size.Should().Be(rows);
            for (var i = 0u; i < rows; i++) {
                double expected = 0;
                for (var k = 0u; k < inner; k++)
                    expected += a[i, k] * v[k];
                ret[i].Should().BeApproximately(expected, 1e-8, $"double GEMV vector [{i}]");
            }
        }

        // ===== Phase 3 (T7): fused bias epilogue =====

        void MultiplyWithBiasAgainstUnfused(uint rows, uint inner, uint cols)
        {
            using var a = _cpu.CreateMatrix(rows, inner, (i, k) => (float)(((i * 31 + k * 17) % 23) - 11) * 0.25f);
            using var b = _cpu.CreateMatrix(inner, cols, (k, j) => (float)(((k * 13 + j * 7) % 19) - 9) * 0.125f);
            using var bias = _cpu.CreateVector(cols, j => (float)(((j * 23 + 5) % 13) - 6) * 0.5f);

            using var fused = a.MultiplyWithBias(b, bias.Segment);
            using var unfused = a.Multiply(b);
            unfused.AddToEachRow(bias.Segment);

            fused.RowCount.Should().Be(rows);
            fused.ColumnCount.Should().Be(cols);
            for (var i = 0u; i < rows; i++)
                for (var j = 0u; j < cols; j++)
                    fused[i, j].Should().Be(unfused[i, j], $"fused [{i},{j}] of {rows}x{inner} * {inner}x{cols}");
        }

        [Theory]
        [InlineData(2, 3, 4)]
        [InlineData(8, 8, 3)]     // N < NB (8) — trailing-column epilogue
        [InlineData(3, 7, 9)]     // row tails + full NB block
        [InlineData(17, 33, 11)]  // row tails + trailing columns
        [InlineData(64, 64, 64)]
        [InlineData(65, 17, 65)]
        [InlineData(512, 128, 512)]
        [InlineData(2048, 64, 1024)] // above-threshold fallback (output 2^21 > 2^20)
        [InlineData(33, 16, 1)]      // GEMV fallback
        public void MultiplyWithBiasMatchesUnfused(uint rows, uint inner, uint cols) => MultiplyWithBiasAgainstUnfused(rows, inner, cols);

        [Fact]
        public void MultiplyWithBiasScalarReference()
        {
            const uint rows = 9, inner = 5, cols = 7;
            using var a = _cpu.CreateMatrix(rows, inner, (i, k) => (float)(((i * 31 + k * 17) % 23) - 11) * 0.25f);
            using var b = _cpu.CreateMatrix(inner, cols, (k, j) => (float)(((k * 13 + j * 7) % 19) - 9) * 0.125f);
            using var bias = _cpu.CreateVector(cols, j => (float)(((j * 23 + 5) % 13) - 6) * 0.5f);
            using var ret = a.MultiplyWithBias(b, bias.Segment);

            for (var i = 0u; i < rows; i++)
                for (var j = 0u; j < cols; j++) {
                    float expected = bias[j];
                    for (var k = 0u; k < inner; k++)
                        expected += a[i, k] * b[k, j];
                    ret[i, j].Should().BeApproximately(expected, 1e-3f, $"fused bias [{i},{j}]");
                }
        }

        [Fact]
        public void MultiplyWithBiasWrapsUnderlyingSegments()
        {
            // bias provided as a strided wrapper (a matrix row) — exercises the operand materialisation.
            const uint rows = 64, inner = 32, cols = 16;
            using var a = _cpu.CreateMatrix(rows, inner, (i, k) => (i + k) * 1e-3f);
            using var b = _cpu.CreateMatrix(inner, cols, (k, j) => (k - j) * 1e-2f);
            using var biasHolder = _cpu.CreateMatrix(2, cols, (r, j) => (r + 1) * 0.25f - 0.25f);
            using var biasRow = biasHolder.GetRow(1); // strided wrapper, Contiguous == null

            using var fused = a.MultiplyWithBias(b, biasRow);
            using var unfused = a.Multiply(b);
            unfused.AddToEachRow(biasRow);
            for (var i = 0u; i < rows; i++)
                for (var j = 0u; j < cols; j++)
                    fused[i, j].Should().Be(unfused[i, j]);
        }

        // ===== Phase 3 (T8): span broadcast ops vs semantics =====

        void BroadcastAgainstIndexer(string op, uint rows, uint cols, bool operandViaWrapper)
        {
            using var a = _cpu.CreateMatrix(rows, cols, (i, j) => (float)(((i * 7 + j * 13) % 17) - 8) * 0.5f);
            var perRow = op is "AddToEachColumn" or "MultiplyEachColumnWith" or "SubtractRowVector";
            var operandSize = perRow ? rows : cols;
            using var operandHolder = _cpu.CreateMatrix(2, operandSize, (r, x) => (float)(((x * 3 + r) % 11) - 5) * 0.25f);
            using var operandVector = _cpu.CreateVector(operandSize, x => (float)(((x * 3 + 1) % 11) - 5) * 0.25f);
            var operand = operandViaWrapper ? operandHolder.GetRow(1) : operandVector.Segment;

            // expected values computed from the pre-op copy
            var before = new float[rows, cols];
            for (var i = 0u; i < rows; i++)
                for (var j = 0u; j < cols; j++)
                    before[i, j] = a[i, j];
            var o = new float[operandSize];
            for (var x = 0u; x < operandSize; x++)
                o[x] = operand[x];

            switch (op) {
                case "AddToEachRow": a.AddToEachRow(operand); break;
                case "AddToEachColumn": a.AddToEachColumn(operand); break;
                case "MultiplyEachRowWith": a.MultiplyEachRowWith(operand); break;
                case "MultiplyEachColumnWith": a.MultiplyEachColumnWith(operand); break;
                case "SubtractRowVector": a.SubtractRowVector(operand); break;
            }

            for (var i = 0u; i < rows; i++)
                for (var j = 0u; j < cols; j++) {
                    float expected = op switch {
                        "AddToEachRow" => before[i, j] + o[j],
                        "AddToEachColumn" => before[i, j] + o[i],
                        "MultiplyEachRowWith" => before[i, j] * o[j],
                        "MultiplyEachColumnWith" => before[i, j] * o[i],
                        "SubtractRowVector" => before[i, j] - o[i],
                        _ => throw new InvalidOperationException(),
                    };
                    a[i, j].Should().Be(expected, $"{op}[{i},{j}] of {rows}x{cols} (wrapper={operandViaWrapper})");
                }
        }

        [Theory]
        [InlineData("AddToEachRow", 3, 4, false)]
        [InlineData("AddToEachRow", 8, 8, false)]
        [InlineData("AddToEachRow", 131, 127, false)]  // parallel path
        [InlineData("AddToEachRow", 131, 127, true)]   // strided operand wrapper
        [InlineData("AddToEachColumn", 3, 4, false)]
        [InlineData("AddToEachColumn", 127, 131, false)]
        [InlineData("AddToEachColumn", 127, 131, true)]
        [InlineData("MultiplyEachRowWith", 5, 9, false)]
        [InlineData("MultiplyEachRowWith", 131, 127, false)]
        [InlineData("MultiplyEachColumnWith", 5, 9, false)]
        [InlineData("MultiplyEachColumnWith", 131, 127, true)]
        [InlineData("SubtractRowVector", 7, 2, false)]
        [InlineData("SubtractRowVector", 131, 127, false)]
        [InlineData("SubtractRowVector", 131, 127, true)]
        public void BroadcastOpsMatchSemantics(string op, uint rows, uint cols, bool operandViaWrapper) => BroadcastAgainstIndexer(op, rows, cols, operandViaWrapper);

        // ===== Cross-cutting: allocation regression for the multiply paths =====

        [Fact]
        public void MultiplyAllocationIsBounded()
        {
            using var a = _cpu.CreateMatrix(256, 256, (i, k) => (i + k + 1) * 1e-3f);
            using var b = _cpu.CreateMatrix(256, 256, (k, j) => (k + j + 1) * 1e-3f);

            // warm the pool
            for (var i = 0; i < 20; i++)
                a.Multiply(b).Dispose();

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++)
                a.Multiply(b).Dispose();
            var growth = GC.GetAllocatedBytesForCurrentThread() - before;

            // 100 same-size results should come from the pool; linear growth would be ~25.6 MB
            growth.Should().BeLessThan(4 * 256 * 256 * sizeof(float), "repeated same-size Multiply calls should reuse pooled buffers");
        }

        [Fact]
        public void MatrixTransposeAndMultiplication()
        {
            using var a = _cpu.CreateMatrix(2, 5, (j, k) => k);
            using var b = _cpu.CreateMatrix(3, 5, (j, k) => j);
            using var cpu = a.TransposeAndMultiply(b);
            using var gpu = Apply(_cuda, a, b, (a, b) => a.TransposeAndMultiply(b));
            using var mkl = Apply(_mkl, a, b, (a, b) => a.TransposeAndMultiply(b));
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixTransposeAndMultiplication2()
        {
            using var a = _cpu.CreateMatrix(2, 6, (j, k) => k);
            using var b = _cpu.CreateMatrix(2, 5, (j, k) => j);
            using var cpu = a.TransposeThisAndMultiply(b);
            using var gpu = Apply(_cuda, a, b, (a, b) => a.TransposeThisAndMultiply(b));
            using var mkl = Apply(_mkl, a, b, (a, b) => a.TransposeThisAndMultiply(b));
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixAdd()
        {
            using var a = _cpu.CreateMatrix(2, 5, (j, k) => k);
            using var b = _cpu.CreateMatrix(2, 5, (j, k) => j);
            using var cpu = a.Add(b);
            using var gpu = Apply(_cuda, a, b, (a, b) => a.Add(b));
            using var mkl = Apply(_mkl, a, b, (a, b) => a.Add(b));
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixSubtract()
        {
            using var a = _cpu.CreateMatrix(2, 5, (j, k) => k);
            using var b = _cpu.CreateMatrix(2, 5, (j, k) => j);

            IMatrix<float> gpu, gpu2;
            using var gpuA = _cuda.CreateMatrix(a);
            using var gpuB = _cuda.CreateMatrix(b);
            {
                var aStr = gpuA.ToString();
                var bStr = gpuB.ToString();
                gpu = gpuA.Subtract(gpuB);
                gpu2 = gpuB.Subtract(gpuA);

                aStr.Should().BeEquivalentTo(gpuA.ToString());
                bStr.Should().BeEquivalentTo(gpuB.ToString());
            }

            IMatrix<float>mkl, mkl2;
            using var simpleA = _mkl.CreateMatrix(a);
            using var simpleB = _mkl.CreateMatrix(b);
            {
                var aStr = simpleA.ToString();
                var bStr = simpleB.ToString();
                mkl = simpleA.Subtract(simpleB);
                mkl2 = simpleB.Subtract(simpleA);

                aStr.Should().BeEquivalentTo(simpleA.ToString());
                bStr.Should().BeEquivalentTo(simpleB.ToString());
            }

            var cpu = a.Subtract(b);
            var cpu2 = b.Subtract(a);
            Math<float>.AreApproximatelyEqual(gpu, cpu).Should().BeTrue();
            Math<float>.AreApproximatelyEqual(gpu2, cpu2).Should().BeTrue();
            Math<float>.AreApproximatelyEqual(mkl, cpu).Should().BeTrue();
            Math<float>.AreApproximatelyEqual(mkl2, cpu2).Should().BeTrue();
            gpu.Dispose();
            gpu2.Dispose();
            mkl.Dispose();
            mkl2.Dispose();
        }

        [Fact]
        public void MatrixPointwiseMultiply()
        {
            using var a = _cpu.CreateMatrix(2, 5, (j, k) => k);
            using var b = _cpu.CreateMatrix(2, 5, (j, k) => j);
            using var cpu = a.PointwiseMultiply(b);
            using var gpu = Apply(_cuda, a, b, (a, b) => a.PointwiseMultiply(b));
            using var mkl = Apply(_mkl, a, b, (a, b) => a.PointwiseMultiply(b));
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixPointwiseDivide()
        {
            using var a = _cpu.CreateMatrix(2, 5, (j, k) => k + 1);
            using var b = _cpu.CreateMatrix(2, 5, (j, k) => j + 1);
            using var cpu = a.PointwiseDivide(b);
            using var gpu = Apply(_cuda, a, b, (a, b) => a.PointwiseDivide(b));
            using var mkl = Apply(_mkl, a, b, (a, b) => a.PointwiseDivide(b));
            AssertSameWithMaxDifference(12, cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixSqrt()
        {
            using var a = _cpu.CreateMatrix(2, 5, (j, k) => k + 1);
            a[0, 0] = -1e-8f;
            using var cpu = a.Sqrt();
            using var gpu = Apply(_cuda, a, a => a.Sqrt());
            using var mkl = Apply(_mkl, a, a => a.Sqrt());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixMultiplyScalar()
        {
            const float scalar = 2.5f;
            using var matrix = _cpu.CreateMatrix(2, 5, (j, k) => k);
            using var gpu = Apply(_cuda, matrix, a => a.Multiply(scalar));
            using var mkl = Apply(_mkl, matrix, a => a.Multiply(scalar));
            using var cpu = matrix.Multiply(scalar);
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixColumn()
        {
            const int index = 7;
            using var a = _cpu.CreateMatrix(13, 17, (j, k) => (j + 1) * (k + 1));
            var cpu = a.GetColumn(index).ToNewArray();
            var gpu = Apply(_cuda, a, a => a.GetColumn(index).ToNewArray());
            var mkl = Apply(_mkl, a, a => a.GetColumn(index).ToNewArray());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixColumnVector()
        {
            const int index = 7;
            using var a = _cpu.CreateMatrix(13, 17, (j, k) => (j + 1) * (k + 1));
            using var cpu = a.GetColumnVector(index);
            using var gpu = Apply(_cuda, a, a => a.GetColumnVector(index));
            using var mkl = Apply(_mkl, a, a => a.GetColumnVector(index));
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixRow()
        {
            const int index = 11;
            using var a = _cpu.CreateMatrix(20, 50, (j, k) => k * j);
            var cpu = a.GetRow(index).ToNewArray();
            var gpu = Apply(_cuda, a, a => a.GetRow(index).ToNewArray());
            var mkl = Apply(_mkl, a, a => a.GetRow(index).ToNewArray());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixRowVector()
        {
            const int index = 11;
            using var a = _cpu.CreateMatrix(20, 50, (j, k) => k * j);
            using var cpu = a.GetRowVector(index);
            using var gpu = Apply(_cuda, a, a => a.GetRowVector(index));
            using var mkl = Apply(_mkl, a, a => a.GetRowVector(index));
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixRowSums()
        {
            using var a = _cpu.CreateMatrix(2, 5, (j, k) => k);
            using var cpu = a.RowSums();
            var gpu = Apply(_cuda, a, a => a.RowSums());
            var mkl = Apply(_mkl, a, a => a.RowSums());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixColumnSums()
        {
            using var a = _cpu.CreateMatrix(2, 5, (j, k) => k);
            using var cpu = a.ColumnSums();
            var gpu = Apply(_cuda, a, a => a.ColumnSums());
            var mkl = Apply(_mkl, a, a => a.ColumnSums());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixAddInPlace()
        {
            using var a = _cpu.CreateMatrix(2, 5, (j, k) => k);
            using var b = _cpu.CreateMatrix(2, 5, (j, k) => j);
            using var gpu = Apply(_cuda, a, b, (a, b) => a.AddInPlace(b, 1.5f, 2.5f));
            using var mkl = Apply(_mkl, a, b, (a, b) => a.AddInPlace(b, 1.5f, 2.5f));
            a.AddInPlace(b, 1.5f, 2.5f);
            AssertSame(a, gpu, mkl);
        }

        [Fact]
        public void MatrixSubtractInPlace()
        {
            using var a = _cpu.CreateMatrix(2, 5, (j, k) => k);
            using var b = _cpu.CreateMatrix(2, 5, (j, k) => j);

            using var gpu = Apply(_cuda, a, b, (a, b) => a.SubtractInPlace(b, 1.5f, 2.5f));
            using var mkl = Apply(_mkl, a, b, (a, b) => a.SubtractInPlace(b, 1.5f, 2.5f));
            a.SubtractInPlace(b, 1.5f, 2.5f);
            AssertSame(a, gpu, mkl);
        }

        [Fact]
        public void MatrixAddToEachRow()
        {
            using var a = _cpu.CreateMatrix(2, 5, (j, k) => k * j);
            using var b = _cpu.CreateVector(5, (i) => i);

            using var gpu = Apply(_cuda, a, b, (a, b) => a.AddToEachRow(b.Segment));
            using var mkl = Apply(_mkl, a, b, (a, b) => a.AddToEachRow(b.Segment));

            a.AddToEachRow(b.Segment);
            AssertSame(a, gpu, mkl);
        }

        [Fact]
        public void MatrixAddToEachColumn()
        {
            using var a = _cpu.CreateMatrix(2, 5, (j, k) => k * j);
            using var b = _cpu.CreateVector(2, (i) => i + 5);

            using var gpu = Apply(_cuda, a, b, (a, b) => a.AddToEachColumn(b.Segment));
            using var mkl = Apply(_mkl, a, b, (a, b) => a.AddToEachColumn(b.Segment));

            a.AddToEachColumn(b.Segment);
            AssertSame(a, gpu, mkl);
        }

        [Fact]
        public void MatrixMultiplyEachRowWith()
        {
            using var a = _cpu.CreateMatrix(2, 5, (j, k) => k * j);
            using var b = _cpu.CreateVector(5, (i) => i);

            using var gpu = Apply(_cuda, a, b, (a, b) => a.MultiplyEachRowWith(b.Segment));
            using var mkl = Apply(_mkl, a, b, (a, b) => a.MultiplyEachRowWith(b.Segment));

            a.MultiplyEachRowWith(b.Segment);
            AssertSame(a, gpu, mkl);
        }

        [Fact]
        public void MatrixMultiplyEachColumnWith()
        {
            using var a = _cpu.CreateMatrix(2, 5, (j, k) => k * j);
            using var b = _cpu.CreateVector(2, (i) => i + 5);

            using var gpu = Apply(_cuda, a, b, (a, b) => a.MultiplyEachColumnWith(b.Segment));
            using var mkl = Apply(_mkl, a, b, (a, b) => a.MultiplyEachColumnWith(b.Segment));

            a.MultiplyEachColumnWith(b.Segment);
            AssertSame(a, gpu, mkl);
        }

        [Fact]
        public void MatrixSigmoidActivation()
        {
            var normalDistribution = _context.CreateNormalDistribution<float>(0, 1);
            using var a = _cpu.CreateMatrix(3, 7, (j, k) => Convert.ToSingle(normalDistribution.Sample()));
            using var cpu = a.Sigmoid();
            using var gpu = Apply(_cuda, a, (a) => a.Sigmoid());
            using var mkl = Apply(_mkl, a, (a) => a.Sigmoid());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixSigmoidDerivative()
        {
            var normalDistribution = _context.CreateNormalDistribution<float>(0, 1);
            using var a = _cpu.CreateMatrix(3, 7, (j, k) => Convert.ToSingle(normalDistribution.Sample()));
            using var cpu = a.SigmoidDerivative();
            using var gpu = Apply(_cuda, a, (a) => a.SigmoidDerivative());
            using var mkl = Apply(_mkl, a, (a) => a.SigmoidDerivative());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixTanhActivation()
        {
            var normalDistribution = _context.CreateNormalDistribution<float>(0, 1);
            using var a = _cpu.CreateMatrix(3, 7, (j, k) => Convert.ToSingle(normalDistribution.Sample()));
            using var cpu = a.Tanh();
            using var gpu = Apply(_cuda, a, a => a.Tanh());
            using var mkl = Apply(_mkl, a, (a) => a.Tanh());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixTanhDerivative()
        {
            var normalDistribution = _context.CreateNormalDistribution<float>(0, 1);
            using var a = _cpu.CreateMatrix(3, 7, (j, k) => Convert.ToSingle(normalDistribution.Sample()));
            using var cpu = a.TanhDerivative();
            using var gpu = Apply(_cuda, a, a => a.TanhDerivative());
            using var mkl = Apply(_mkl, a, a => a.TanhDerivative());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixReluActivation()
        {
            var normalDistribution = _context.CreateNormalDistribution<float>(0, 1);
            using var a = _cpu.CreateMatrix(3, 7, (j, k) => Convert.ToSingle(normalDistribution.Sample()));
            using var cpu = a.Relu();
            using var gpu = Apply(_cuda, a, a => a.Relu());
            using var mkl = Apply(_mkl, a, a => a.Relu());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixReluDerivative()
        {
            var normalDistribution = _context.CreateNormalDistribution<float>(0, 1);
            using var a = _cpu.CreateMatrix(3, 7, (j, k) => Convert.ToSingle(normalDistribution.Sample()));
            using var cpu = a.ReluDerivative();
            using var gpu = Apply(_cuda, a, a => a.ReluDerivative());
            using var mkl = Apply(_mkl, a, a => a.ReluDerivative());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixLeakyReluActivation()
        {
            var normalDistribution = _context.CreateNormalDistribution<float>(0, 1);
            using var a = _cpu.CreateMatrix(3, 7, (j, k) => Convert.ToSingle(normalDistribution.Sample()));
            using var cpu = a.LeakyRelu();
            using var gpu = Apply(_cuda, a, a => a.LeakyRelu());
            using var mkl = Apply(_mkl, a, a => a.LeakyRelu());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixLeakyReluDerivative()
        {
            var normalDistribution = _context.CreateNormalDistribution<float>(0, 1);
            using var a = _cpu.CreateMatrix(3, 7, (j, k) => Convert.ToSingle(normalDistribution.Sample()));
            using var cpu = a.LeakyReluDerivative();
            using var gpu = Apply(_cuda, a, a => a.LeakyReluDerivative());
            using var mkl = Apply(_mkl, a, a => a.LeakyReluDerivative());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixGeluActivation()
        {
            var normalDistribution = _context.CreateNormalDistribution<float>(0, 1);
            using var a = _cpu.CreateMatrix(3, 7, (j, k) => Convert.ToSingle(normalDistribution.Sample()));
            using var cpu = a.Gelu();
            using var gpu = Apply(_cuda, a, a => a.Gelu());
            using var mkl = Apply(_mkl, a, a => a.Gelu());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixGeluDerivative()
        {
            var normalDistribution = _context.CreateNormalDistribution<float>(0, 1);
            using var a = _cpu.CreateMatrix(3, 7, (j, k) => Convert.ToSingle(normalDistribution.Sample()));
            using var cpu = a.GeluDerivative();
            using var gpu = Apply(_cuda, a, a => a.GeluDerivative());
            using var mkl = Apply(_mkl, a, a => a.GeluDerivative());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixGeluKnownValues()
        {
            // Pins the tanh-approximation GELU to its definition: GELU(0)=0 and GELU'(0)=0.5 exactly,
            // saturation at the extremes, and mid-range values matching published references. The exact
            // erf-based GELU differs from the tanh approximation by at most ~1e-3, so ranges cover both.
            using var a = _cpu.CreateMatrix(1, 5, (_, j) => j switch { 0u => 0f, 1u => 1f, 2u => 2f, 3u => 5f, 4u => -5f, _ => 0f });
            using var g = a.Gelu();
            g[0, 0].Should().Be(0f);
            g[0, 1].Should().BeInRange(0.840f, 0.842f);     // GELU(1): exact 0.84134, tanh approx ~0.84120
            g[0, 2].Should().BeInRange(1.953f, 1.956f);     // GELU(2): exact 1.95450
            g[0, 3].Should().BeApproximately(5f, 1e-4f);    // GELU saturates to x for large positive x
            g[0, 4].Should().BeApproximately(0f, 1e-4f);    // GELU tends to 0 for very negative x

            using var d = a.GeluDerivative();
            d[0, 0].Should().BeApproximately(0.5f, 1e-6f);  // GELU'(0) = 0.5 exactly
            d[0, 1].Should().BeInRange(1.082f, 1.085f);     // GELU'(1): exact 1.08331
        }

        [Fact]
        public void MatrixSoftmaxActivation()
        {
            var normalDistribution = _context.CreateNormalDistribution<float>(0, 1);
            using var a = _cpu.CreateMatrix(3, 7, (j, k) => Convert.ToSingle(normalDistribution.Sample()));
            using var cpu = a.Softmax();
            using var gpu = Apply(_cuda, a, a => a.Softmax());
            using var mkl = Apply(_mkl, a, a => a.Softmax());
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixSoftmaxPerRow()
        {
            var normalDistribution = _context.CreateNormalDistribution<float>(0, 1);
            using var a = _cpu.CreateMatrix(3, 7, (j, k) => Convert.ToSingle(normalDistribution.Sample()));
            var cpu = a.SoftmaxPerRow().Select(x => _cpu.CreateVector(x)).ToArray();
            var gpu = Apply(_cuda, a, a => a.SoftmaxPerRow().Select(x => _cuda.CreateVector(x)).ToArray());
            var mkl = Apply(_mkl, a, a => a.SoftmaxPerRow().Select(x => _mkl.CreateVector(x)).ToArray());
            AssertSameAndThenDispose(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixRowVector2()
        {
            var normalDistribution = _context.CreateNormalDistribution<float>(0, 1);
            using var a = _cpu.CreateMatrix(3, 7, (j, k) => Convert.ToSingle(normalDistribution.Sample()));
            var cpu = 3.AsRange().Select(a.GetRowVector).ToArray();
            var gpu = Apply(_cuda, a, a => 3.AsRange().Select(a.GetRowVector).ToArray());
            var mkl = Apply(_mkl, a, a => 3.AsRange().Select(a.GetRowVector).ToArray());
            AssertSameAndThenDispose(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixRowVectorsTransposed()
        {
            var normalDistribution = _context.CreateNormalDistribution<float>(0, 1);
            using var a = _cpu.CreateMatrix(3, 7, (j, k) => Convert.ToSingle(normalDistribution.Sample()));
            using var aT = a.Transpose();
            var cpu = 3.AsRange().Select(aT.GetColumnVector).ToArray();
            var gpu = Apply(_cuda, aT, aT => 3.AsRange().Select(aT.GetColumnVector).ToArray());
            var mkl = Apply(_mkl, aT, aT => 3.AsRange().Select(aT.GetColumnVector).ToArray());
            AssertSameAndThenDispose(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixSoftmaxDerivative()
        {
            var normalDistribution = _context.CreateNormalDistribution<float>(0, 1);
            using var a = _cpu.CreateMatrix(3, 7, (j, k) => Convert.ToSingle(normalDistribution.Sample()));
            var cpu = _cpu.SoftmaxDerivative(a.Segment);
            var gpu = Apply(_cuda, a, a => _cuda.SoftmaxDerivative(a.Segment));
            var mkl = Apply(_mkl, a, a => _mkl.SoftmaxDerivative(a.Segment));
            AssertSameAndThenDispose(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixSoftmaxPerRowDerivative()
        {
            var normalDistribution = _context.CreateNormalDistribution<float>(0, 1);
            using var a = _cpu.CreateMatrix(3, 7, (j, k) => Convert.ToSingle(normalDistribution.Sample()));
            var cpu = a.SoftmaxPerRow();
            var gpu = Apply(_cuda, a, a => a.SoftmaxPerRow());
            var mkl = Apply(_mkl, a, a => a.SoftmaxPerRow());

            var cpu2 = a.SoftmaxDerivativePerRow(cpu);
            var gpu2 = Apply(_cuda, a, a2 => a2.SoftmaxDerivativePerRow(gpu));
            var mkl2 = Apply(_mkl, a, a2 => a2.SoftmaxDerivativePerRow(mkl));

            AssertSameAndThenDispose(8, cpu, gpu, mkl);
            AssertSameAndThenDispose(8, cpu2, gpu2, mkl2);
        }

        // ===== Phase 4 (T9): SoftmaxDerivativePerRow without the transpose =====

        /// <summary>
        /// The T9 rewrite reads rows directly instead of via a materialised Transpose(). Verify
        /// element-for-element equality against the explicit old formulation (transpose +
        /// GetColumnVector(i)), across shapes incl. row/col tails and a wider matrix.
        /// </summary>
        void SoftmaxDerivativePerRowAgainstTransposeReference(uint rows, uint cols)
        {
            using var a = _cpu.CreateMatrix(rows, cols, (i, j) => (float)(((i * 29 + j * 13) % 19) - 9) * 0.125f);
            var softmaxRows = a.SoftmaxPerRow();
            try {
                // new path
                var derived = a.SoftmaxDerivativePerRow(softmaxRows);

                // old path reference: transpose then per-row column-vector multiply
                using var transposed = a.Transpose();
                var derivatives = _cpu.MultiSoftmaxDerivative(softmaxRows);
                try {
                    derived.Length.Should().Be((int)rows);
                    for (uint i = 0; i < rows; i++) {
                        using var derivative = derivatives[i];
                        using var row = transposed.GetColumnVector(i);
                        using var sm = derivative.Multiply(row);
                        var actual = derived[i].ToNewArray();
                        var expected = sm.Segment.ToNewArray();
                        actual.Length.Should().Be(expected.Length, $"row {i}");
                        for (var k = 0; k < expected.Length; k++)
                            actual[k].Should().BeApproximately(expected[k], 1e-5f, $"row {i} element {k} of {rows}x{cols}");
                    }
                }
                finally {
                    derivatives.DisposeAll();
                }
            }
            finally {
                softmaxRows.DisposeAll();
            }
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(3, 7)]
        [InlineData(8, 8)]
        [InlineData(33, 17)]
        [InlineData(64, 64)]
        [InlineData(9, 129)]
        public void SoftmaxDerivativePerRowMatchesTransposeReference(uint rows, uint cols) => SoftmaxDerivativePerRowAgainstTransposeReference(rows, cols);

        [Fact]
        public void MatrixNewMatrixFromRows()
        {
            var rows = new uint[] { 7, 8, 9 };
            using var a = _cpu.CreateMatrix(13, 17, (j, k) => (k + 1) * (j + 1));
            using var cpu = a.GetNewMatrixFromRows(rows);
            using var gpu = Apply(_cuda, a, a => a.GetNewMatrixFromRows(rows));
            using var mkl = Apply(_mkl, a, a => a.GetNewMatrixFromRows(rows));
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixNewMatrixFromColumns()
        {
            var cols = new uint[] { 1, 2, 9 };
            using var a = _cpu.CreateMatrix(12, 13, (j, k) => (k + 1) * (j + 1));
            using var cpu = a.GetNewMatrixFromColumns(cols);
            using var gpu = Apply(_cuda, a, a => a.GetNewMatrixFromColumns(cols));
            using var mkl = Apply(_mkl, a, a => a.GetNewMatrixFromColumns(cols));
            AssertSame(cpu, gpu, mkl);
        }

        //[Fact]
        //public void MatrixClearRows()
        //{
        //    var rows = new uint[] { 1, 2, 9 };
        //    using var a = _cpu.CreateMatrix(13, 12, (j, k) => k + 1);
        //    using var gpu = Apply(_cuda, a, a => a.ClearRows(rows));
        //    using var mkl = Apply(_mkl, a, a => a.ClearRows(rows));
        //    a.ClearRows(rows);
        //    AssertSame(a, gpu, mkl);
        //}

        //[Fact]
        //public void MatrixClearColumns()
        //{
        //    var cols = new uint[] { 1, 2, 7 };
        //    using var a = _cpu.CreateMatrix(18, 13, (j, k) => k + 1);
        //    using var gpu = Apply(_cuda, a, a => a.ClearColumns(cols));
        //    using var mkl = Apply(_mkl, a, a => a.ClearColumns(cols));
        //    a.ClearColumns(cols);
        //    AssertSame(a, gpu, mkl);
        //}

        [Fact]
        public void MatrixClear()
        {
            using var a = _cpu.CreateMatrix(15, 23, (j, k) => k + 1);
            using var gpu = Apply(_cuda, a, a => a.Clear());
            using var mkl = Apply(_mkl, a, a => a.Clear());
            a.Clear();
            AssertSame(a, gpu, mkl);
        }

        [Fact]
        public void MatrixClone()
        {
            using var a = _cpu.CreateMatrix(12, 7, (j, k) => k + 1);
            using var cpu = a.Clone();
            using var gpu = Apply(_cuda, a, a => a.Clone());
            using var mkl = Apply(_mkl, a, a => a.Clone());
            AssertSame(cpu, gpu, mkl);
        }

        //[Fact]
        //public void MatrixReadWrite()
        //{
        //    var a = _cpu.CreateMatrix(7, 20, (x, y) => x * 10 + y);

        //    // test Numerics -> Numerics serialisation
        //    var serialised = a.Data;
        //    var b = _cpu.CreateMatrix(serialised);
        //    FloatMath.AreApproximatelyEqual(a, b).Should().BeTrue();

        //    // test Numerics -> Cuda serialisation
        //    using var c = _cuda.CreateMatrix(serialised);
        //    FloatMath.AreApproximatelyEqual(a, c).Should().BeTrue();

        //    // test Cuda -> Cuda serialisation
        //    var serialised2 = c.Data;
        //    using (var d = _cuda.CreateMatrix(serialised2))
        //        FloatMath.AreApproximatelyEqual(a, d).Should().BeTrue();

        //    // test Cuda -> Numerics serialisation
        //    var e = _cpu.CreateMatrix(c.Data);
        //    FloatMath.AreApproximatelyEqual(a, e).Should().BeTrue();
        //}

        [Fact]
        public void MatrixConcatColumns()
        {
            var rand = new Random();
            using var a = _cpu.CreateMatrix(4000, 300, (x, y) => Convert.ToSingle(rand.NextDouble()));
            using var b = _cpu.CreateMatrix(200, 300, (x, y) => Convert.ToSingle(rand.NextDouble()));
            using var cpu = a.ConcatBelow(b);
            using var gpu = Apply(_cuda, a, b, (a, b) => a.ConcatBelow(b));
            using var mkl = Apply(_mkl, a, b, (a, b) => a.ConcatBelow(b));
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixConcatRows()
        {
            var rand = new Random();
            using var a = _cpu.CreateMatrix(300, 4000, (x, y) => Convert.ToSingle(rand.NextDouble()));
            using var b = _cpu.CreateMatrix(300, 200, (x, y) => Convert.ToSingle(rand.NextDouble()));
            using var cpu = a.ConcatRight(b);
            using var gpu = Apply(_cuda, a, b, (a, b) => a.ConcatRight(b));
            using var mkl = Apply(_mkl, a, b, (a, b) => a.ConcatRight(b));
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void MatrixSplitColumns()
        {
            const int position = 2000;
            var rand = new Random();
            using var a = _cpu.CreateMatrix(6000, 3000, (x, y) => Convert.ToSingle(rand.NextDouble()));
            var (top, bottom) = a.SplitAtRow(position);

            using (var gpuA = _cuda.CreateMatrix(a)) {
                var (top2, bottom2) = gpuA.SplitAtRow(position);
                using var m1 = top2;
                using var m2 = bottom2;
                Math<float>.AreApproximatelyEqual(m1, top).Should().BeTrue();
                Math<float>.AreApproximatelyEqual(m2, bottom).Should().BeTrue();
            }

            using (var simpleA = _mkl.CreateMatrix(a)) {
                var (top2, bottom2) = simpleA.SplitAtRow(position);
                using var m1 = top2;
                using var m2 = bottom2;
                Math<float>.AreApproximatelyEqual(m1, top).Should().BeTrue();
                Math<float>.AreApproximatelyEqual(m2, bottom).Should().BeTrue();
            }
            top.Dispose();
            bottom.Dispose();
        }

        [Fact]
        public void MatrixSplitRows()
        {
            const int position = 2000;
            var rand = new Random();
            using var a = _cpu.CreateMatrix(6000, 3000, (x, y) => Convert.ToSingle(rand.NextDouble()));
            var (left, right) = a.SplitAtColumn(position);

            using var gpuA = _cuda.CreateMatrix(a);
            {
                var (left2, right2) = gpuA.SplitAtColumn(position);
                using var m1 = left2;
                using var m2 = right2;
                Math<float>.AreApproximatelyEqual(m1, left).Should().BeTrue();
                Math<float>.AreApproximatelyEqual(m2, right).Should().BeTrue();
            }

            using (var simpleA = _mkl.CreateMatrix(a)) {
                var (left2, right2) = simpleA.SplitAtColumn(position);
                using var m1 = left2;
                using var m2 = right2;
                Math<float>.AreApproximatelyEqual(m1, left).Should().BeTrue();
                Math<float>.AreApproximatelyEqual(m2, right).Should().BeTrue();
            }
            left.Dispose();
            right.Dispose();
        }

        [Fact]
        public void MatrixL1Regularisation()
        {
            using var a = _cpu.CreateMatrix(6, 3, (x, y) => x * 2 + y);
            const float operand = 2f;
            using var gpu = Apply(_cuda, a, a => a.L1RegularisationInPlace(operand));
            using var mkl = Apply(_mkl, a, a => a.L1RegularisationInPlace(operand));
            a.L1RegularisationInPlace(operand);
            AssertSame(a, gpu, mkl);
        }

        //[Fact]
        //public void MatrixColumnL2Norm()
        //{
        //    var a = _cpu.CreateMatrix(6, 3, (x, y) => x * 2 + y);
        //    using var cpu = a.ColumnL2Norm();
        //    using var gpu = Apply(_cuda, a, a => a.ColumnL2Norm());
        //    using var mkl = Apply(_mkl, a, a => a.ColumnL2Norm());
        //    AssertSame(cpu, gpu, mkl);
        //}

        //[Fact]
        //public void MatrixRowL2Norm()
        //{
        //    using var a = _cpu.CreateMatrix(6, 3, (x, y) => x * 2 + y);
        //    using var cpu = a.RowL2Norm();
        //    using var gpu = Apply(_cuda, a, a => a.RowL2Norm());
        //    using var mkl = Apply(_mkl, a, a => a.RowL2Norm());
        //    AssertSame(cpu, gpu, mkl);
        //}

        //[Fact]
        //public void MatrixPointwiseDivideRows()
        //{
        //    using var a = _cpu.CreateMatrix(6, 3, (x, y) => x * 2 + y);
        //    using var b = _cpu.CreateVector(6, i => i);
        //    using var gpu = Apply(_cuda, a, b, (a, b) => a.PointwiseDivideRows(b));
        //    using var mkl = Apply(_mkl, a, b, (a, b) => a.PointwiseDivideRows(b));
        //    a.PointwiseDivideRows(b);
        //    AssertSame(a, gpu, mkl);
        //}

        //[Fact]
        //public void MatrixPointwiseDivideColumns()
        //{
        //    using var a = _cpu.CreateMatrix(6, 3, (x, y) => x * 2 + y);
        //    using var b = _cpu.CreateVector(3, i => i);
        //    using var gpu = Apply(_cuda, a, b, (a, b) => a.PointwiseDivideColumns(b));
        //    using var mkl = Apply(_mkl, a, b, (a, b) => a.PointwiseDivideColumns(b));
        //    a.PointwiseDivideColumns(b);
        //    AssertSame(a, gpu, mkl);
        //}

        //[Fact]
        //public void MatrixDiagonal()
        //{
        //    using var a = _cpu.CreateMatrix(6, 6, (x, y) => x * 2 + y);
        //    using var cpu = a.Diagonal();
        //    using var gpu = Apply(_cuda, a, a => a.Diagonal());
        //    using var mkl = Apply(_mkl, a, a => a.Diagonal());
        //    AssertSame(cpu, gpu, mkl);
        //}

        [Fact]
        public void MatrixPow()
        {
            using var a = _cpu.CreateMatrix(6, 3, (x, y) => x * 2 + y);
            const float operand = 2.5f;
            using var cpu = a.Pow(operand);
            using var gpu = Apply(_cuda, a, a => a.Pow(operand));
            using var mkl = Apply(_mkl, a, a => a.Pow(operand));
            AssertSameWithMaxDifference(12, cpu, gpu, mkl);
        }

        //[Fact]
        //public void MatrixGetRowSegment()
        //{
        //    using var a = _cpu.CreateMatrix(12, 18, (x, y) => x * 2 + y);
        //    using var cpu = a.GetRowSegment(1, 2, 5);
        //    using var gpu = Apply(_cuda, a, a => a.GetRowSegment(1, 2, 5));
        //    using var mkl = Apply(_mkl, a, a => a.GetRowSegment(1, 2, 5));
        //    AssertSame(cpu, gpu, mkl);
        //}

        //[Fact]
        //public void MatrixGetColumnSegment()
        //{
        //    using var a = _cpu.CreateMatrix(9, 8, (x, y) => (x + 1) * (y + 1));
        //    using var cpu = a.GetColumnSegment(1, 2, 5);
        //    using var gpu = Apply(_cuda, a, a => a.GetColumnSegment(1, 2, 5));
        //    using var mkl = Apply(_mkl, a, a => a.GetColumnSegment(1, 2, 5));
        //    AssertSame(cpu, gpu, mkl);
        //}

        [Fact]
        public void MatrixConstrain()
        {
            var distribution = _context.CreateNormalDistribution<float>(0, 5);
            using var cpu = _cpu.CreateMatrix(100, 100, (x, y) => Convert.ToSingle(distribution.Sample()));
            using var gpu = Apply(_cuda, cpu, a => a.ConstrainInPlace(-2f, 2f));
            using var mkl = Apply(_mkl, cpu, a => a.ConstrainInPlace(-2f, 2f));
            cpu.ConstrainInPlace(-2f, 2f);
            AssertSame(cpu, gpu, mkl);
        }

        [Fact]
        public void TestIdentity()
        {
            using var a = _cpu.CreateIdentityMatrix(1000);
            using var gpuA = _cuda.CreateIdentityMatrix(1000);
            using var a2 = gpuA;
            using var simpleA = _mkl.CreateIdentityMatrix(1000);
            using var a3 = simpleA;
            AssertSame(a, a2, a3);
        }

        //[Fact]
        //public void MatrixSvd()
        //{
        //    using var a = _mkl.CreateMatrix(2, 2);
        //    a[0, 0] = 4;
        //    a[0, 1] = 7;
        //    a[1, 0] = 2;
        //    a[1, 1] = 6;

        //    var (u, s, vt) = a.Svd();
        //    using var cpuU = u;
        //    using var cpuVt = vt;
        //    using var cpuS = s;

        //    using var gpuA = _cuda.CreateMatrix(a);
        //    var (u2, s2, vt2) = gpuA.Svd();
        //    using var gpuU = u2;
        //    using var gpuVt = vt2;
        //    using var gpuS = s2;

        //    FloatMath.AreApproximatelyEqual(cpuU, gpuU).Should().BeTrue();
        //    FloatMath.AreApproximatelyEqual(cpuVt, gpuVt).Should().BeTrue();
        //    FloatMath.AreApproximatelyEqual(cpuS, gpuS).Should().BeTrue();
        //}

        [Fact]
        public void MatrixToVector()
        {
            using var matrix = _cpu.CreateMatrix(3, 4, (x, y) => (x + 1) * (y + 1));
            using var vector = matrix.Reshape();
            using var matrix2 = vector.Reshape(3, 4);
            Math<float>.AreApproximatelyEqual(matrix, matrix2);

            using var gpuMatrix = _cuda.CreateMatrix(matrix);
            using var gpuVector = gpuMatrix.Reshape();
            using var gpuMatrix2 = gpuVector.Reshape(3, 4);
            Math<float>.AreApproximatelyEqual(gpuMatrix, gpuMatrix2).Should().BeTrue();

            using var mklMatrix = _mkl.CreateMatrix(matrix);
            using var mklVector = mklMatrix.Reshape();
            using var mklMatrix2 = mklVector.Reshape(3, 4);
            Math<float>.AreApproximatelyEqual(mklMatrix, mklMatrix2).Should().BeTrue();

            AssertSame(matrix2, gpuMatrix2, mklMatrix2);
        }

        [Fact]
        public void MatrixSvdBasic()
        {
            // Test basic SVD correctness with a simple 2x2 matrix
            using var a = _cpu.CreateMatrix(2, 2, false);
            a[0, 0] = 4f;
            a[1, 0] = 7f;
            a[0, 1] = 2f;
            a[1, 1] = 6f;

            var (u, s, vt) = a.Svd();

            try {
                // Verify singular values are positive
                for (uint i = 0; i < s.Size; i++) {
                    s[i].Should().BeGreaterThan(0f);
                }

                // Verify singular values are sorted in descending order
                if (s.Size > 1) {
                    for (uint i = 0; i < s.Size - 1; i++) {
                        s[i].Should().BeGreaterThan(s[i + 1] - Math<float>.AlmostZero);
                    }
                }

                // Reconstruct original matrix: A = U * S * V^T
                using var sDiag = _cpu.CreateDiagonalMatrix([..s.Segment.Values]);
                using var reconstructed = u.Multiply(sDiag).Multiply(vt);

                Math<float>.AreApproximatelyEqual(a, reconstructed, 5).Should().BeTrue();
            }
            finally {
                u.Dispose();
                s.Dispose();
                vt.Dispose();
            }
        }

        [Fact]
        public void MatrixSvdRectangular()
        {
            // Test SVD with a rectangular matrix (3x2)
            using var a = _cpu.CreateMatrix(3, 2, false);
            a[0, 0] = 1f; a[1, 0] = 2f; a[2, 0] = 3f;
            a[0, 1] = 4f; a[1, 1] = 5f; a[2, 1] = 6f;

            var (u, s, vt) = a.Svd();

            try {
                // Verify singular values are positive
                for (uint i = 0; i < s.Size; i++) {
                    s[i].Should().BeGreaterThan(0f);
                }

                // Reconstruct original matrix: A = U * S * V^T
                using var sDiag = _cpu.CreateDiagonalMatrix([..s.Segment.Values]);
                using var reconstructed = u.Multiply(sDiag).Multiply(vt);

                Math<float>.AreApproximatelyEqual(a, reconstructed, 5).Should().BeTrue();
            }
            finally {
                u.Dispose();
                s.Dispose();
                vt.Dispose();
            }
        }

        [Fact]
        public void MatrixSvdTall()
        {
            // Regression test: the base Svd crashed on tall matrices (rows < columns) because it
            // used the rank-deficient A^T A Gram matrix. It now uses the full-rank A A^T instead.
            using var a = _cpu.CreateMatrix(2, 4, false);
            a[0, 0] = 1f; a[0, 1] = 2f; a[0, 2] = 3f; a[0, 3] = 4f;
            a[1, 0] = 4f; a[1, 1] = 3f; a[1, 2] = 2f; a[1, 3] = 1f;

            var (u, s, vt) = a.Svd();

            try {
                // Economy shapes for a 2x4 matrix: U 2x2, S 2, VT 2x4
                u.RowCount.Should().Be(2u);
                u.ColumnCount.Should().Be(2u);
                s.Size.Should().Be(2u);
                vt.RowCount.Should().Be(2u);
                vt.ColumnCount.Should().Be(4u);

                // Singular values are positive and in descending order
                for (uint i = 0; i < s.Size; i++) {
                    s[i].Should().BeGreaterThan(0f);
                    if (i > 0)
                        s[i - 1].Should().BeGreaterThanOrEqualTo(s[i]);
                }

                // Reconstruct original matrix: A = U * S * VT
                using var sDiag = _cpu.CreateDiagonalMatrix([..s.Segment.Values]);
                using var reconstructed = u.Multiply(sDiag).Multiply(vt);
                Math<float>.AreApproximatelyEqual(a, reconstructed, 8).Should().BeTrue();
            }
            finally {
                u.Dispose();
                s.Dispose();
                vt.Dispose();
            }
        }

        [Fact]
        public void MatrixSvdIdentity()
        {
            // Test SVD with identity matrix (should have singular values of 1)
            var size = 4u;
            using var a = _cpu.CreateIdentityMatrix(size);

            var (u, s, vt) = a.Svd();

            try {
                // All singular values should be 1 for identity matrix
                for (uint i = 0; i < size; i++) {
                    Math<float>.AreApproximatelyEqual(s[i], 1f).Should().BeTrue();
                }

                // Reconstruct original matrix: A = U * S * V^T
                using var sDiag = _cpu.CreateDiagonalMatrix([..s.Segment.Values]);
                using var reconstructed = u.Multiply(sDiag).Multiply(vt);

                Math<float>.AreApproximatelyEqual(a, reconstructed, 5).Should().BeTrue();
            }
            finally {
                u.Dispose();
                s.Dispose();
                vt.Dispose();
            }
        }

        [Fact]
        public void MatrixSvdRandom()
        {
            // Test SVD with random matrices to verify reconstruction
            var rand = new Random(42);
            
            for (int testNum = 0; testNum < 3; testNum++) {
                using var a = _cpu.CreateMatrix(5, 4, (_, _) => Convert.ToSingle(rand.NextDouble()));

                var (u, s, vt) = a.Svd();

                try {
                    // Verify singular values are positive
                    for (uint i = 0; i < s.Size; i++) {
                        s[i].Should().BeGreaterThan(0f);
                    }

                    // Reconstruct and verify
                    using var sDiag = _cpu.CreateDiagonalMatrix([..s.Segment.Values]);
                    using var reconstructed = u.Multiply(sDiag).Multiply(vt);

                    Math<float>.AreApproximatelyEqual(a, reconstructed, 10).Should().BeTrue();
                }
                finally {
                    u.Dispose();
                    s.Dispose();
                    vt.Dispose();
                }
            }
        }

        [Fact]
        public void MatrixReduceDimensionsWithSvd()
        {
            // Test dimensionality reduction using SVD
            using var a = _cpu.CreateMatrix(5, 3, (x, y) => x * 2 + y + 1f);

            // Reduce to 2 dimensions
            using var reduced = a.ReduceDimensionsWithSvd(2);

            // Check that the result has correct dimensions
            reduced.RowCount.Should().Be(2u);
            reduced.ColumnCount.Should().Be(a.ColumnCount);
        }
    }
}
