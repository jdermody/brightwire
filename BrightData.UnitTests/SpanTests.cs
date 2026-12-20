using System;
using System.Linq;
using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    public class SpanTests : UnitTestBase
    {
        [Fact]
        public void ZipParallel()
        {
            var v1 = CreateFloatSpan(512);
            var v2 = CreateFloatSpan(512);
            using var output = v1.ZipParallel(v2, (x, y) => x + y);
            var outputSpan = output.Span;
            for (var i = 0; i < 512; i++) {
                outputSpan[i].Should().Be(v1[i] + v2[i]);
            }
        }

        [Fact]
        public void MapParallel()
        {
            var v1 = CreateFloatSpan(512);
            using var output = v1.MapParallel(x => x * 2);
            var outputSpan = output.Span;
            for (var i = 0; i < 512; i++) {
                outputSpan[i].Should().Be(v1[i] * 2);
            }
        }

        [Fact]
        public void MapParallel2()
        {
            var v1 = CreateFloatSpan(512);
            using var output = v1.MapParallel((i, x) => x * i);
            var outputSpan = output.Span;
            for (var i = 0; i < 512; i++) {
                outputSpan[i].Should().Be(v1[i] * i);
            }
        }

        [Fact]
        public void SearchSpan()
        {
            Span<float> span = stackalloc float[32];
            for (var i = 0; i < 32; i++)
                span[i] = -16 + i;
            span.AsReadOnly().Search(2).Single().Should().Be(18);
        }

        [Fact]
        public void GetRankedIndices()
        {
            Span<float> span = stackalloc float[32];
            for (var i = 0; i < 32; i++)
                span[i] = 16 - i;
            var indices = span.AsReadOnly().GetRankedIndices();
            indices.Length.Should().Be(32);
            indices.Should().ContainInConsecutiveOrder(32.AsRange().Select(i => 31 - i));
        }

        [Fact]
        public void TransposeLargeMatrix_MatchesSerialResult()
        {
            // Large matrices take the parallel top-level split (>= Consts.MinimumSizeForParallel in
            // either dimension); verify all three paths against a serial per-element transpose using
            // the column-major convention the matrix types use.
            VerifyTranspose((uint)(Consts.MinimumSizeForParallel + 100), 37);   // row-parallel path
            VerifyTranspose(7, (uint)(Consts.MinimumSizeForParallel + 100));    // column-parallel path
            VerifyTranspose(64, 64);                                            // serial path

            static void VerifyTranspose(uint rows, uint columns)
            {
                var data = new float[(int)(rows * columns)];
                for (var i = 0; i < data.Length; i++)
                    data[i] = i;

                var (transposed, outRows, outColumns) = data.AsReadOnly().Transpose(rows, columns);
                using var owner = transposed;
                outRows.Should().Be(columns);
                outColumns.Should().Be(rows);

                // Column-major: output[c * columns + r] == input[r * rows + c]
                var expected = new float[data.Length];
                for (uint c = 0; c < rows; c++)
                    for (uint r = 0; r < columns; r++)
                        expected[c * columns + r] = data[r * rows + c];

                transposed.Span.SequenceEqual(expected).Should().BeTrue($"{rows}x{columns} transpose mismatch");
            }
        }
    }
}
