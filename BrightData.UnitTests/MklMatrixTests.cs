using System;
using BrightData;
using BrightData.Helper;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    /// <summary>
    /// MKL-specific matrix tests that do not require CUDA (derived from <see cref="CpuBase"/>).
    /// </summary>
    public class MklMatrixTests : CpuBase
    {
        static IMatrix<float> CreateTestMatrix(LinearAlgebraProvider<float> lap, uint rows, uint cols)
            => lap.CreateMatrix(rows, cols, (x, y) => (x + 1f) * (y + 1f) + 1f);

        [Theory]
        [InlineData(3, 3)]
        [InlineData(4, 2)]
        [InlineData(2, 4)]
        public void SvdDoesNotCorruptSourceMatrix(uint rows, uint cols)
        {
            using var a = CreateTestMatrix(_mkl, rows, cols);
            var before = a.Segment.ToNewArray();

            var (u, s, vt) = a.Svd();
            try
            {
                var after = a.Segment.ToNewArray();
                after.Should().BeEquivalentTo(before, "Svd() must not modify the source matrix");
            }
            finally
            {
                u.Dispose();
                s.Dispose();
                vt.Dispose();
            }
        }

        [Theory]
        [InlineData(3, 3)]
        [InlineData(4, 2)]
        [InlineData(2, 4)]
        public void SvdReconstructsOriginalMatrix(uint rows, uint cols)
        {
            using var a = CreateTestMatrix(_mkl, rows, cols);
            var original = a.Segment.ToNewArray();

            var (u, s, vt) = a.Svd();
            try
            {
                // Singular values should be positive and in descending order
                for (uint i = 0; i < s.Size; i++)
                {
                    s[i].Should().BeGreaterThan(0f);
                    if (i > 0)
                        s[i - 1].Should().BeGreaterThanOrEqualTo(s[i]);
                }

                // Reconstruct A = U_k * S * VT_k (MKL returns the full decomposition)
                var k = Math.Min(rows, cols);
                using var sDiag = _mkl.CreateDiagonalMatrix([.. s.Segment.Values]);
                using var uK = u.GetNewMatrixFromColumns(k.AsRange());
                using var vtK = vt.GetNewMatrixFromRows(k.AsRange());
                using var reconstructed = uK.Multiply(sDiag).Multiply(vtK);

                Math<float>.AreApproximatelyEqual(original, reconstructed.Segment.ToNewArray(), 5)
                    .Should().BeTrue("U * S * VT should reconstruct the original matrix");
            }
            finally
            {
                u.Dispose();
                s.Dispose();
                vt.Dispose();
            }
        }

        [Fact]
        public void MultiplyWithMismatchedDimensionsThrows()
        {
            using var a = _mkl.CreateMatrix(2, 3, false);
            using var b = _mkl.CreateMatrix(4, 2, false);
            // a.ColumnCount (3) != b.RowCount (4)
            Assert.Throws<ArgumentException>(() => a.Multiply(b));
        }

        [Fact]
        public void TransposeAndMultiplyWithMismatchedDimensionsThrows()
        {
            using var a = _mkl.CreateMatrix(2, 3, false);
            using var b = _mkl.CreateMatrix(2, 4, false);
            // a.ColumnCount (3) != b.ColumnCount (4)
            Assert.Throws<ArgumentException>(() => a.TransposeAndMultiply(b));
        }

        [Fact]
        public void TransposeThisAndMultiplyWithMismatchedDimensionsThrows()
        {
            using var a = _mkl.CreateMatrix(2, 3, false);
            using var b = _mkl.CreateMatrix(4, 2, false);
            // a.RowCount (2) != b.RowCount (4)
            Assert.Throws<ArgumentException>(() => a.TransposeThisAndMultiply(b));
        }
    }
}