using System;
using System.Linq;
using System.Threading.Tasks;
using BrightData.Types;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    public class BitVectorUnitTests
    {
        [Fact]
        public void CountOfSetBits()
        {
            var v1 = new BitVector(8) {
                [0] = true,
                [2] = true,
                [5] = true
            };
            v1.CountOfSetBits().Should().Be(3);
        }

        [Fact]
        public void Range()
        {
            var v1 = new BitVector(8);
            for (var i = 2; i <= 6; i++)
                v1[i].Should().BeFalse();
            v1.SetBits(2..6);
            for (var i = 2; i < 6; i++)
                v1[i].Should().BeTrue();
        }

        [Fact]
        public void ContiguousRanges()
        {
            var v1 = new BitVector(8);
            v1.SetBits(2..4);
            v1.SetBits(6..8);
            var ranges = v1.GetContiguousRanges().ToList();
            ranges.Should().HaveCount(2);
            ranges[0].Should().Be(new Range(2, 4));
            ranges[1].Should().Be(new Range(6, 8));
        }

        [Fact]
        public void ContiguousRanges2()
        {
            var v1 = new BitVector(8);
            v1.SetBits(2..4);
            v1.SetBits(4..8);
            var ranges = v1.GetContiguousRanges().ToList();
            ranges.Should().HaveCount(1);
            ranges[0].Should().Be(new Range(2, 8));
        }

        [Fact]
        public void ClearBits()
        {
            var v1 = new BitVector(8);
            v1.SetBits(..8);
            v1.CountOfSetBits().Should().Be(8);
            v1.Clear();
            v1.CountOfSetBits().Should().Be(0);
        }

        [Fact]
        public void Xor()
        {
            var v1 = new BitVector(8) {
                [2] = true
            };
            var v2 = new BitVector(8) {
                [2] = true,
                [4] = true
            };
            var result = v1.XorWith(v2);
            result[2].Should().BeFalse();
            result[4].Should().BeTrue();
        }

        [Fact]
        public void UnionWith()
        {
            var v1 = new BitVector(8) {
                [2] = true
            };
            var v2 = new BitVector(8) {
                [4] = true
            };
            var result = v1.UnionWith(v2);
            result[2].Should().BeTrue();
            result[4].Should().BeTrue();
        }

        [Fact]
        public void IntersectionWith()
        {
            var v1 = new BitVector(8) {
                [2] = true
            };
            var v2 = new BitVector(8) {
                [2] = true,
                [4] = true
            };
            var result = v1.IntersectionWith(v2);
            result[2].Should().BeTrue();
            result[4].Should().BeFalse();
        }

        [Fact]
        public void HammingDistance()
        {
            var v1 = new BitVector(8) {
                [2] = true,
                [3] = true
            };
            var v2 = new BitVector(8) {
                [3] = true,
                [4] = true
            };

            var distance = v1.HammingDistance(v2);
            distance.Should().Be(2);
        }

        [Fact]
        public void IndexerBounds()
        {
            var v = new BitVector(8);
            // Bit-level bounds: indices at or beyond Size must throw, including the
            // word-boundary case (index == Size) that the old word-level check allowed.
            Assert.Throws<ArgumentException>(() => { _ = v[8]; });
            Assert.Throws<ArgumentException>(() => { _ = v[-1]; });
            Assert.Throws<ArgumentException>(() => { _ = v[64]; });
            // In-range indices still work, including the last valid bit.
            v[7] = true;
            v[7].Should().BeTrue();
            v[0].Should().BeFalse();
        }

        [Fact]
        public void SetBitsRejectsInvalidRanges()
        {
            var v = new BitVector(8);
            // Reversed range
            Assert.Throws<ArgumentException>(() => v.SetBits(5..2));
            // End beyond the vector
            Assert.Throws<ArgumentException>(() => v.SetBits(2..9));
            // Start beyond the vector
            Assert.Throws<ArgumentException>(() => v.SetBits(9..10));
            // Valid range still applies
            v.SetBits(2..6);
            for (var i = 2; i < 6; i++)
                v[i].Should().BeTrue();
        }

        [Fact]
        public void IndexerSetFalseIsIdempotent()
        {
            // Writing false to a bit must always clear it, even if it is already clear.
            var v = new BitVector(8);
            v[3] = false;
            v[3].Should().BeFalse();
            var v2 = new BitVector(300);
            v2[255] = false;
            v2[255].Should().BeFalse();
            v.CountOfSetBits().Should().Be(0);
            v2.CountOfSetBits().Should().Be(0);
        }

        [Fact]
        public void ReadOnlyBitVectorIndexerBounds()
        {
            // ReadOnlyBitVector is a ref struct and cannot be captured by a lambda, so
            // each assertion constructs one inline.
            Assert.Throws<ArgumentException>(() => { _ = new ReadOnlyBitVector(new ulong[1], 8)[8]; });
            Assert.Throws<ArgumentException>(() => { _ = new ReadOnlyBitVector(new ulong[1], 8)[-1]; });
            Assert.Throws<ArgumentException>(() => { _ = new ReadOnlyBitVector(new ulong[1], 8)[64]; });
        }

        [Fact]
        public void GetRequiredSizeBoundaries()
        {
            Assert.Equal(0u, BitVector.GetRequiredSize(0));
            Assert.Equal(1u, BitVector.GetRequiredSize(1));
            Assert.Equal(1u, BitVector.GetRequiredSize(64));
            Assert.Equal(2u, BitVector.GetRequiredSize(65));
            Assert.Equal(2u, BitVector.GetRequiredSize(128));
            Assert.Equal(3u, BitVector.GetRequiredSize(129));
        }

        [Fact]
        public void EmptyVector()
        {
            BitVector.Empty.Size.Should().Be(0);
            BitVector.Empty.CountOfSetBits().Should().Be(0);
            BitVector.Empty.ToString().Should().BeEmpty();
        }

        [Fact]
        public void UintIndexerRoundTrips()
        {
            var v = new BitVector(300);
            v[255u] = true;
            v[255u].Should().BeTrue();
            v[64u].Should().BeFalse();
            Assert.Throws<ArgumentException>(() => { _ = v[300u]; });
        }

        [Fact]
        public void MemoryConstructorSharesStorage()
        {
            var data = new ulong[1];
            var v = new BitVector(new Memory<ulong>(data), 8);
            v[2] = true;
            Assert.Equal(1UL << 2, data[0]);
            v.Data.Length.Should().Be(1);
            v.Size.Should().Be(8);
        }

        [Fact]
        public void SpanConstructorCopiesStorage()
        {
            var data = new ulong[1];
            var v = new BitVector(data.AsSpan(), 8);
            v[2] = true;
            // The span constructor copies, so the source array is untouched.
            data[0].Should().Be(0);
            v[2].Should().BeTrue();
        }

        [Fact]
        public void SetBitsAcrossWordBoundary()
        {
            var v = new BitVector(128);
            v.SetBits(60..70);
            v[59].Should().BeFalse();
            for (var i = 60; i < 70; i++)
                v[i].Should().BeTrue();
            v[70].Should().BeFalse();
            v.CountOfSetBits().Should().Be(10);
        }

        [Fact]
        public void SetBitsWithFromEndOperator()
        {
            var v = new BitVector(8);
            v.SetBits(^3..^0);
            v[4].Should().BeFalse();
            for (var i = 5; i < 8; i++)
                v[i].Should().BeTrue();
            v.CountOfSetBits().Should().Be(3);
        }

        [Fact]
        public void SetBitsEmptyRange()
        {
            var v = new BitVector(8);
            v.SetBits(3..3);
            v.CountOfSetBits().Should().Be(0);
        }

        [Fact]
        public void XorInPlace()
        {
            var a = new BitVector(8);
            a.SetBits(0..4); // {0,1,2,3}
            var b = new BitVector(8);
            b.SetBits(2..6); // {2,3,4,5}
            a.XorInPlace(b);
            a.CountOfSetBits().Should().Be(4);
            a[0].Should().BeTrue();
            a[1].Should().BeTrue();
            a[2].Should().BeFalse();
            a[3].Should().BeFalse();
            a[4].Should().BeTrue();
            a[5].Should().BeTrue();
            a[6].Should().BeFalse();
        }

        [Fact]
        public void UnionAndIntersectionInPlace()
        {
            var a = new BitVector(8);
            a.SetBits(0..4); // {0,1,2,3}
            var b = new BitVector(8);
            b.SetBits(2..6); // {2,3,4,5}

            a.UnionInPlace(b); // {0..5}
            a.CountOfSetBits().Should().Be(6);
            a[0].Should().BeTrue();
            a[5].Should().BeTrue();
            a[6].Should().BeFalse();

            var i = new BitVector(8);
            i.SetBits(0..4);
            i.IntersectionInPlace(b); // {2,3}
            i.CountOfSetBits().Should().Be(2);
            i[2].Should().BeTrue();
            i[3].Should().BeTrue();
            i[0].Should().BeFalse();
            i[4].Should().BeFalse();
        }

        [Fact]
        public void InPlaceOperationsRejectDifferentWordCounts()
        {
            var small = new BitVector(8);   // 1 word
            var large = new BitVector(128); // 2 words
            Assert.Throws<ArgumentException>(() => small.XorInPlace(large));
            Assert.Throws<ArgumentException>(() => small.UnionInPlace(large));
            Assert.Throws<ArgumentException>(() => small.IntersectionInPlace(large));
        }

        [Fact]
        public void ExceptComputesSetDifference()
        {
            var a = new BitVector(8);
            a.SetBits(0..6); // {0..5}
            var b = new BitVector(8);
            b.SetBits(2..4); // {2,3}
            var result = a.Except(b);
            result.CountOfSetBits().Should().Be(4);
            result[0].Should().BeTrue();
            result[1].Should().BeTrue();
            result[2].Should().BeFalse();
            result[3].Should().BeFalse();
            result[4].Should().BeTrue();
            result[5].Should().BeTrue();
        }

        [Fact]
        public void CloneIsIndependent()
        {
            var v = new BitVector(8);
            v.SetBits(1..3);
            var clone = ExtensionMethods.Clone(v);
            clone[1].Should().BeTrue();
            clone[0] = true;
            v[0].Should().BeFalse();
            clone[1] = false;
            v[1].Should().BeTrue();
        }

        [Fact]
        public void CountOfSetBitsAcrossMultipleWords()
        {
            var v = new BitVector(300);
            for (var i = 0; i < 300; i += 7)
                v[i] = true;
            v.CountOfSetBits().Should().Be(43); // 0, 7, ..., 294
        }

        [Fact]
        public void HammingDistanceAcrossWords()
        {
            var a = new BitVector(300);
            var b = new BitVector(300);
            a[100] = true; // shared bit, word 1
            b[100] = true;
            a[200] = true; // differing bits, words 3 and 4
            b[201] = true;
            a.HammingDistance(b).Should().Be(2);
        }

        [Fact]
        public void ToStringFormatsBits()
        {
            var v = new BitVector(4);
            v[1] = true;
            v[3] = true;
            v.ToString().Should().Be("0101");
        }

        [Fact]
        public void ToStringTruncatesLongVectors()
        {
            var v = new BitVector(200);
            v[1] = true;
            v[130] = true; // beyond the 128-bit display window
            var s = v.ToString();
            s.Length.Should().Be(131); // 128 chars + "..."
            s.Should().StartWith("01");
            s.Should().EndWith("...");
            for (var i = 2; i < 128; i++)
                s[i].Should().Be('0');
        }

        [Fact]
        public void DataAsBytesMatchesWordSize()
        {
            var v = new BitVector(8);
            v[0] = true;
            v.DataAsBytes.Length.Should().Be(8); // 1 ulong word = 8 bytes
            v.DataAsBytes[0].Should().Be(1);     // little-endian
        }

        [Fact]
        public void ConcurrentWritesToDistinctBits()
        {
            var v = new BitVector(4096);
            Parallel.For(0, 4096, i => v[i] = true);
            v.CountOfSetBits().Should().Be(4096);
        }

        [Fact]
        public void ReadOnlyBitVectorReadsUnderlyingData()
        {
            var data = new ulong[] { 1UL << 3 };
            var v = new ReadOnlyBitVector(data, 8);
            Assert.False(v[0]);
            Assert.True(v[3]);
            Assert.False(v[7]);
            v.Size.Should().Be(8);
            v.ToString().Should().Be("00010000");
            v.DataAsBytes.Length.Should().Be(8);
            v.CountOfSetBits().Should().Be(1);
            v.AsSpan().Length.Should().Be(1);
        }

        [Fact]
        public void ReadOnlyBitVectorReflectsSourceChanges()
        {
            var data = new ulong[] { 0 };
            var v = new ReadOnlyBitVector(data, 8);
            Assert.False(v[5]);
            data[0] = 1UL << 5;
            // The read-only vector is a view, not a copy.
            Assert.True(v[5]);
        }

        [Fact]
        public void ConstructorsRejectUndersizedData()
        {
            // 129 bits needs 3 words; two words must be rejected.
            Assert.Throws<ArgumentException>(() => { _ = new BitVector(new Memory<ulong>(new ulong[2]), 129); });
            Assert.Throws<ArgumentException>(() => { _ = new BitVector(new ulong[2].AsSpan(), 129); });
            Assert.Throws<ArgumentException>(() => { _ = new ReadOnlyBitVector(new ulong[2], 129); });
            // An exact fit is fine.
            var v = new BitVector(new Memory<ulong>(new ulong[3]), 129);
            v.Size.Should().Be(129);
        }

        [Fact]
        public void SpanConstructorMasksPaddingBits()
        {
            // The final word carries garbage in the padding region; it must not be counted,
            // and the source array must not be modified (the constructor copies).
            var data = new ulong[] { ulong.MaxValue };
            var v = new BitVector(data.AsSpan(), 8);
            data[0].Should().Be(ulong.MaxValue);
            v.CountOfSetBits().Should().Be(8);
            v.HammingDistance(new BitVector(8)).Should().Be(8);
        }

        [Fact]
        public void SetBitsFullRangeAndWordAligned()
        {
            var v = new BitVector(300);
            v.SetBits(0..300);
            v.CountOfSetBits().Should().Be(300);

            var w = new BitVector(300);
            w.SetBits(64..192); // exactly words 1 and 2
            w.CountOfSetBits().Should().Be(128);
            w[63].Should().BeFalse();
            w[64].Should().BeTrue();
            w[191].Should().BeTrue();
            w[192].Should().BeFalse();
        }

        [Fact]
        public void ConcurrentSetBitsOnOverlappingRanges()
        {
            // Chunks of 240 bits share boundary words, forcing the CAS loops to retry.
            var v = new BitVector(4096);
            Parallel.For(0, 18, chunk => {
                var start = chunk * 240;
                var end = Math.Min(start + 240, 4096);
                if (start < end)
                    v.SetBits(new Range(start, end));
            });
            v.CountOfSetBits().Should().Be(4096);
        }

        [Fact]
        public void GetContiguousRangesOnReadOnlyBitVector()
        {
            // Word 0: bits 0, 1, 3. Word 1: global bit 64 - bit 71 is beyond Size and ignored.
            var data = new ulong[] { 0b1011, 0b10000001 };
            var v = new ReadOnlyBitVector(data, 70);
            var ranges = v.GetContiguousRanges().ToList();
            ranges.Should().HaveCount(3);
            ranges[0].Should().Be(new Range(0, 2));
            ranges[1].Should().Be(new Range(3, 4));
            ranges[2].Should().Be(new Range(64, 65));
        }
    }
}
