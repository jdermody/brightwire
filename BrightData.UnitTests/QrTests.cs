using System;
using AwesomeAssertions;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using Xunit;

namespace BrightData.UnitTests
{
    /// <summary>
    /// Tests for the thin QR decomposition (Q m x k, R k x n, k = min(m, n)) on the standard
    /// and MKL providers: Q must have orthonormal columns and Q * R must reconstruct A.
    /// </summary>
    public class QrTests : CpuBase
    {
        static void AssertQr(LinearAlgebraProvider<float> lap, uint rows, uint columns)
        {
            var a = lap.CreateMatrix(rows, columns, (r, c) => MathF.Sin((r + 1) * 1.7f + c * 2.3f) * 0.5f + 0.1f * ((int)r - (int)c));
            var (q, r) = a.Qr();
            var k = Math.Min(rows, columns);
            q.RowCount.Should().Be(rows);
            q.ColumnCount.Should().Be(k);
            r.RowCount.Should().Be(k);
            r.ColumnCount.Should().Be(columns);

            // R is upper triangular.
            for (uint i = 0; i < k; i++)
                for (uint j = 0; j < i; j++)
                    r[i, j].Should().BeApproximately(0f, 1e-6f);

            // Q^T Q = I.
            using var qtq = q.TransposeThisAndMultiply(q);
            for (uint i = 0; i < k; i++)
                for (uint j = 0; j < k; j++)
                    qtq[i, j].Should().BeApproximately(i == j ? 1f : 0f, 1e-4f, $"Q^T Q[{i},{j}] must be identity");

            // Q R = A.
            using var qr = q.Multiply(r);
            for (uint i = 0; i < rows; i++)
                for (uint j = 0; j < columns; j++)
                    qr[i, j].Should().BeApproximately(a[i, j], 1e-4f, $"Q R[{i},{j}] must reconstruct A");
        }

        [Theory]
        [InlineData(5u, 3u)]
        [InlineData(3u, 5u)]
        [InlineData(4u, 4u)]
        [InlineData(1u, 1u)]
        [InlineData(8u, 2u)]
        public void StandardProviderQr(uint rows, uint columns) => AssertQr(_cpu, rows, columns);

        [Theory]
        [InlineData(5u, 3u)]
        [InlineData(3u, 5u)]
        [InlineData(4u, 4u)]
        [InlineData(8u, 2u)]
        public void MklProviderQr(uint rows, uint columns) => AssertQr(_mkl, rows, columns);

        [Fact]
        public void QrRejectsEmptyMatrix()
        {
            var a = _cpu.CreateMatrix(0, 3, (_, _) => 0f);
            Action act = () => a.Qr();
            act.Should().Throw<InvalidOperationException>();
        }
    }
}
