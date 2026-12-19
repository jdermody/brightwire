using System;
using System.Linq;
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
        public void ReadOnlyBitVectorIndexerBounds()
        {
            // ReadOnlyBitVector is a ref struct and cannot be captured by a lambda, so
            // each assertion constructs one inline.
            Assert.Throws<ArgumentException>(() => { _ = new ReadOnlyBitVector(new ulong[1], 8)[8]; });
            Assert.Throws<ArgumentException>(() => { _ = new ReadOnlyBitVector(new ulong[1], 8)[-1]; });
            Assert.Throws<ArgumentException>(() => { _ = new ReadOnlyBitVector(new ulong[1], 8)[64]; });
        }
    }
}
