using System;
using System.Collections.Generic;
using AwesomeAssertions;
using BrightData.Buffer;
using BrightData.Types;
using Xunit;

namespace BrightData.UnitTests
{
    /// <summary>
    /// Tests for the generated span tuple family (see Types\SpanTuples\SpanTuple.tt). The family is
    /// generated for sizes 2-12 (a single item tuple would just be a span), so these tests focus on
    /// the smallest sizes, 2 and 3.
    /// </summary>
    public class SpanTupleTests
    {
        [Fact]
        public void SingleTypeSpanTuple_PopulatesItemsSizesAndByteSizes()
        {
            Span<int> a = [1, 2, 3];
            Span<int> b = [4];

            var tuple = SingleTypeSpanTuple.Create(a, b);
            tuple.Item1.ToArray().Should().Equal(1, 2, 3);
            tuple.Item2.ToArray().Should().Equal(4);
            tuple.Sizes.Should().Equal(3, 1);
            tuple.ByteSizes.Should().Equal(12, 4);

            var tuple3 = SingleTypeSpanTuple.Create(a, b, a);
            tuple3.Item1.ToArray().Should().Equal(1, 2, 3);
            tuple3.Item2.ToArray().Should().Equal(4);
            tuple3.Item3.ToArray().Should().Equal(1, 2, 3);
            tuple3.Sizes.Should().Equal(3, 1, 3);
            tuple3.ByteSizes.Should().Equal(12, 4, 12);
        }

        [Fact]
        public void SingleTypeSpanTuple_ForEachVisitsItemsInOrder()
        {
            Span<int> a = [10, 20];
            Span<int> b = [30];
            var tuple = SingleTypeSpanTuple.Create(a, b);

            var visited = new List<(int Index, int First)>();
            tuple.ForEach<int>((span, index) => visited.Add((index, span.Length > 0 ? span[0] : 0)));

            visited.Should().Equal((0, 10), (1, 30));
        }
        [Fact]
        public void ReadOnlySingleTypeSpanTuple_PopulatesItemsSizesAndByteSizes()
        {
            ReadOnlySpan<int> a = [1, 2];
            ReadOnlySpan<int> b = [3];

            var tuple = ReadOnlySingleTypeSpanTuple.Create(a, b);
            tuple.Item1.ToArray().Should().Equal(1, 2);
            tuple.Item2.ToArray().Should().Equal(3);
            tuple.Sizes.Should().Equal(2, 1);
            tuple.ByteSizes.Should().Equal(8, 4);

            var tuple3 = ReadOnlySingleTypeSpanTuple.Create(a, a, b);
            tuple3.Item1.ToArray().Should().Equal(1, 2);
            tuple3.Item2.ToArray().Should().Equal(1, 2);
            tuple3.Item3.ToArray().Should().Equal(3);
            tuple3.Sizes.Should().Equal(2, 2, 1);
            tuple3.ByteSizes.Should().Equal(8, 8, 4);
        }

        [Fact]
        public void ReadOnlySingleTypeSpanTuple_ForEachVisitsItemsInOrder()
        {
            ReadOnlySpan<long> a = [1, 2];
            ReadOnlySpan<long> b = [3];
            var tuple = ReadOnlySingleTypeSpanTuple.Create(a, b);

            var indices = new List<int>();
            tuple.ForEach<long>((span, index) => indices.Add(index));

            indices.Should().Equal(0, 1);
        }

        [Fact]
        public void MultiTypeSpanTuple_PopulatesItemsSizesAndByteSizes()
        {
            Span<short> a = [1, 2];
            Span<float> b = [3.5f];

            var tuple = MultiTypeSpanTuple.Create(a, b);
            tuple.Item1.ToArray().Should().Equal((short)1, (short)2);
            tuple.Item2.ToArray().Should().Equal(3.5f);
            tuple.Sizes.Should().Equal(2, 1);
            tuple.ByteSizes.Should().Equal(4, 4);

            Span<short> c = [9];
            Span<double> d = [1.0, 2.0];
            Span<byte> e = [7];
            var tuple3 = MultiTypeSpanTuple.Create(c, d, e);
            tuple3.Item1.ToArray().Should().Equal((short)9);
            tuple3.Item2.ToArray().Should().Equal(1.0, 2.0);
            tuple3.Item3.ToArray().Should().Equal((byte)7);
            tuple3.Sizes.Should().Equal(1, 2, 1);
            tuple3.ByteSizes.Should().Equal(2, 16, 1);
        }

        [Fact]
        public void MultiTypeSpanTuple_ForEachCastsEachItemToTargetType()
        {
            Span<int> a = [0x04030201];
            Span<short> b = [0x0201];
            var tuple = MultiTypeSpanTuple.Create(a, b);

            var indices = new List<int>();
            var bytes = new List<byte>();
            tuple.ForEach<byte>((span, index) => {
                indices.Add(index);
                bytes.AddRange(span.ToArray());
            });

            // items are visited in order and each is cast to its raw byte representation (little endian)
            indices.Should().Equal(0, 1);
            bytes.Should().Equal(1, 2, 3, 4, 1, 2);
        }
        [Fact]
        public void ReadOnlyMultiTypeSpanTuple_PopulatesItemsSizesAndByteSizes()
        {
            ReadOnlySpan<int> a = [1, 2, 3];
            ReadOnlySpan<float> b = [4.0f];

            var tuple = ReadOnlyMultiTypeSpanTuple.Create(a, b);
            tuple.Item1.ToArray().Should().Equal(1, 2, 3);
            tuple.Item2.ToArray().Should().Equal(4.0f);
            tuple.Sizes.Should().Equal(3, 1);
            tuple.ByteSizes.Should().Equal(12, 4);

            ReadOnlySpan<int> c = [];
            ReadOnlySpan<double> d = [5.0, 6.0];
            ReadOnlySpan<byte> e = [7, 8];
            var tuple3 = ReadOnlyMultiTypeSpanTuple.Create(c, d, e);
            tuple3.Item1.Length.Should().Be(0);
            tuple3.Item2.ToArray().Should().Equal(5.0, 6.0);
            tuple3.Item3.ToArray().Should().Equal((byte)7, (byte)8);
            tuple3.Sizes.Should().Equal(0, 2, 2);
            tuple3.ByteSizes.Should().Equal(0, 16, 2);
        }

        [Fact]
        public void CombineAndReadBack_SingleTypeRoundTrip()
        {
            Span<float> a = [1.5f, 2.5f];
            Span<float> b = [3.5f];
            var tuple = SingleTypeSpanTuple.Create(a, b);

            var data = BlockHeader.Combine(tuple);
            var (item1, item2) = data.GetTupleFromBlockHeader<float, float>();

            item1.ToArray().Should().Equal(1.5f, 2.5f);
            item2.ToArray().Should().Equal(3.5f);
        }

        [Fact]
        public void CombineAndReadBack_ReadOnlySingleTypeRoundTrip()
        {
            ReadOnlySpan<long> a = [1, 2];
            ReadOnlySpan<long> b = [3];
            ReadOnlySpan<long> c = [];
            var tuple = ReadOnlySingleTypeSpanTuple.Create(a, b, c);

            var data = BlockHeader.Combine(tuple);
            var (item1, item2, item3) = data.GetTupleFromBlockHeader<long, long, long>();

            item1.ToArray().Should().Equal(1, 2);
            item2.ToArray().Should().Equal(3);
            item3.Length.Should().Be(0);
        }

        [Fact]
        public void CombineAndReadBack_MultiTypeRoundTrip()
        {
            Span<short> a = [1, 2, 3];
            Span<double> b = [4.0];
            Span<byte> c = [];
            var tuple = MultiTypeSpanTuple.Create(a, b, c);

            var data = BlockHeader.Combine(tuple);
            var (item1, item2, item3) = data.GetTupleFromBlockHeader<short, double, byte>();

            item1.ToArray().Should().Equal((short)1, (short)2, (short)3);
            item2.ToArray().Should().Equal(4.0);
            item3.Length.Should().Be(0);
        }

        [Fact]
        public void CombineAndReadBack_ReadOnlyMultiTypeRoundTrip()
        {
            ReadOnlySpan<int> a = [1, 2];
            ReadOnlySpan<float> b = [3.0f, 4.0f, 5.0f];
            var tuple = ReadOnlyMultiTypeSpanTuple.Create(a, b);

            var data = BlockHeader.Combine(tuple);
            var (item1, item2) = data.GetTupleFromBlockHeader<int, float>();

            item1.ToArray().Should().Equal(1, 2);
            item2.ToArray().Should().Equal(3.0f, 4.0f, 5.0f);
        }
        [Fact]
        public void GetTupleFromBlockHeader_ThrowsWhenDataTooSmall()
        {
            ReadOnlyMemory<byte> tooSmallFor2 = new byte[2 * BlockHeader.StructSize - 1];
            var act2 = () => tooSmallFor2.GetTupleFromBlockHeader<int, float>();
            act2.Should().Throw<ArgumentException>()
                .Which.Message.Should().Contain("too small to contain 2 block headers");

            ReadOnlyMemory<byte> tooSmallFor3 = new byte[3 * BlockHeader.StructSize - 1];
            var act3 = () => tooSmallFor3.GetTupleFromBlockHeader<int, float, double>();
            act3.Should().Throw<ArgumentException>()
                .Which.Message.Should().Contain("too small to contain 3 block headers");
        }

        [Fact]
        public void GetTupleFromBlockHeader_AcceptsExactHeaderSizeWithEmptyBlocks()
        {
            // two empty blocks: the buffer holds only the two headers
            var tuple = MultiTypeSpanTuple.Create(Span<short>.Empty, Span<float>.Empty);
            var data = BlockHeader.Combine(tuple);
            data.Length.Should().Be(2 * BlockHeader.StructSize);

            var (item1, item2) = data.GetTupleFromBlockHeader<short, float>();
            item1.Length.Should().Be(0);
            item2.Length.Should().Be(0);
        }
    }
}