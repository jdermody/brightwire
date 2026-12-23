using System;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph.Node.Attention;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// The KV-cache incremental-attention primitive: feeding one new query row at a time against
    /// the accumulated K/V cache must reproduce the full-sequence causal attention output row by
    /// row (this is what makes per-token generation with a cache correct).
    /// </summary>
    public class KvCacheIncrementalTests : CpuBase
    {
        static IMatrix<float> MakeRows(LinearAlgebraProvider<float> lap, uint rows, uint dim, float seed) =>
            lap.CreateMatrix(rows, dim, (i, j) => seed * (i + 1) * (j + 2) + 0.01f * j * j * (i + 1));

        [Fact]
        public void IncrementalMatchesFullSequenceRowByRow()
        {
            const uint rows = 5, dim = 4;
            var scale = 1f / (float)Math.Sqrt(dim);
            var q = MakeRows(_cpu, rows, dim, 0.03f);
            var k = MakeRows(_cpu, rows, dim, 0.02f);
            var v = MakeRows(_cpu, rows, dim, 0.04f);

            var (_, full) = AttentionMath.ForwardHead(_cpu, q, k, v, scale, causal: true);

            for (uint t = 0; t < rows; t++) {
                // Cache = rows 0..t (past + the new row), query = row t only.
                using var qNew = _cpu.CreateMatrix(1, dim, (i, j) => q[t, j]);
                using var kCache = _cpu.CreateMatrix(t + 1, dim, (i, j) => k[i, j]);
                using var vCache = _cpu.CreateMatrix(t + 1, dim, (i, j) => v[i, j]);
                using var incremental = AttentionMath.ForwardHeadIncremental(_cpu, qNew, kCache, vCache, scale, t);
                incremental.RowCount.Should().Be(1);
                for (uint j = 0; j < dim; j++)
                    incremental[0, j].Should().BeApproximately(full[t, j], 1e-5f,
                        $"incremental row {t} must match full-sequence row {t} at column {j}");
            }
        }

        [Fact]
        public void MultiRowStepIsCausal()
        {
            const uint rows = 4, dim = 4;
            var scale = 1f / (float)Math.Sqrt(dim);
            var q = MakeRows(_cpu, rows, dim, 0.03f);
            var k = MakeRows(_cpu, rows, dim, 0.02f);
            var v = MakeRows(_cpu, rows, dim, 0.04f);
            var (_, full) = AttentionMath.ForwardHead(_cpu, q, k, v, scale, causal: true);

            // One call with pastCount 2 and two new rows (2, 3) — row 2 must not see row 3.
            using var qNew = _cpu.CreateMatrix(2, dim, (i, j) => q[2 + i, j]);
            using var kCache = _cpu.CreateMatrix(rows, dim, (i, j) => k[i, j]);
            using var vCache = _cpu.CreateMatrix(rows, dim, (i, j) => v[i, j]);
            using var incremental = AttentionMath.ForwardHeadIncremental(_cpu, qNew, kCache, vCache, scale, pastCount: 2);
            for (uint i = 0; i < 2; i++)
                for (uint j = 0; j < dim; j++)
                    incremental[i, j].Should().BeApproximately(full[2 + i, j], 1e-5f,
                        $"multi-row incremental step row {2 + i} must match full-sequence row {2 + i}");
        }

        [Fact]
        public void RejectsCacheOfWrongLength()
        {
            var q = MakeRows(_cpu, 1, 4, 0.1f);
            var k = MakeRows(_cpu, 3, 4, 0.1f);
            var v = MakeRows(_cpu, 3, 4, 0.1f);
            Action act = () => AttentionMath.ForwardHeadIncremental(_cpu, q, k, v, 0.5f, pastCount: 1);
            act.Should().Throw<ArgumentException>("pastCount 1 + 1 query row does not match a 3-row cache");
        }
    }
}
