using System;
using System.Collections.Generic;
using System.Linq;
using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;
using BrightData.Helper;
using BrightData.Types;

namespace BrightData.UnitTests
{
    public class BinaryDataTests : UnitTestBase
    {
        [Fact]
        public void TestSize()
        {
            Unsafe.SizeOf<BinaryData>().Should().Be(Unsafe.SizeOf<byte[]>());
        }

        [Fact]
        public void Serialisation()
        {
            var first = new BinaryData(1, 2, 3, 4);
            var data = first.GetData();
            var reader = new BinaryReader(new MemoryStream(data));
            var second = _context.Create<BinaryData>(reader);
            second.Should().BeEquivalentTo(first);
        }

        [Fact]
        public void Equality()
        {
            var first = new BinaryData(1, 2, 3, 4);
            var second = new BinaryData(1, 2, 3, 4);
            first.Should().BeEquivalentTo(second);
            first.ToString().Should().Be(second.ToString());
            var set = new HashSet<BinaryData> {
                first, second
            };
            set.Count.Should().Be(1);
        }

        [Fact]
        public void DefaultIsTreatedAsEmpty()
        {
            var empty = default(BinaryData);
            empty.Size.Should().Be(0);
            empty.Data.Length.Should().Be(0);
            empty.DataAsBytes.Length.Should().Be(0);
            empty.ReadOnlySpan.Length.Should().Be(0);
            empty.ReadOnlyMemory.Length.Should().Be(0);
            empty.ContiguousMemory.Length.Should().Be(0);
            empty.ToString().Should().NotBeNullOrEmpty();
            empty.Should().Be(BinaryData.Empty);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(4)]
        [InlineData(8)]
        [InlineData(9)]
        [InlineData(64)]
        [InlineData(100)]
        public void SerialisationRoundTripsAllSizes(int size)
        {
            var data = new byte[size];
            System.Random.Shared.NextBytes(data);
            var first = new BinaryData(data);
            var reader = new BinaryReader(new MemoryStream(first.GetData()));
            var second = _context.Create<BinaryData>(reader);
            second.Should().Be(first);
            second.Data.ToArray().Should().BeEquivalentTo(data);
        }

        [Fact]
        public void SerialisationThrowsOnNegativeSize()
        {
            var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                writer.Write(-1);
            stream.Position = 0;
            var reader = new BinaryReader(stream);
            var action = () => _context.Create<BinaryData>(reader);
            action.Should().Throw<InvalidDataException>();
        }

        [Fact]
        public void SerialisationThrowsOnTruncatedData()
        {
            var first = new BinaryData(1, 2, 3, 4, 5, 6, 7, 8, 9);
            var data = first.GetData();
            var truncated = data.Take(data.Length - 3).ToArray();
            var reader = new BinaryReader(new MemoryStream(truncated));
            var action = () => _context.Create<BinaryData>(reader);
            action.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void MemoryConstructorUsesUnderlyingArrayWhenNotSliced()
        {
            var data = new byte[] { 1, 2, 3 };
            var binary = new BinaryData((ReadOnlyMemory<byte>)data);
            binary.Data.ToArray().Should().BeEquivalentTo(data);
            binary.Size.Should().Be(3);
        }

        [Fact]
        public void MemoryConstructorCopiesWhenSliced()
        {
            var data = new byte[] { 1, 2, 3, 4, 5 };
            var binary = new BinaryData(data.AsMemory(2, 2));
            binary.Data.ToArray().Should().BeEquivalentTo(new byte[] { 3, 4 });
            binary.Size.Should().Be(2);
        }

        [Fact]
        public void SpanConstructorCopiesData()
        {
            var data = new byte[] { 1, 2, 3 };
            var binary = new BinaryData((ReadOnlySpan<byte>)data);
            data[0] = 99; // mutate the source - the BinaryData must be unaffected
            binary.Data.ToArray().Should().BeEquivalentTo(new byte[] { 1, 2, 3 });
        }

        [Fact]
        public void EqualityOperators()
        {
            var first = new BinaryData(1, 2, 3);
            var second = new BinaryData(1, 2, 3);
            var third = new BinaryData(1, 2, 4);
            (first == second).Should().BeTrue();
            (first != second).Should().BeFalse();
            (first == third).Should().BeFalse();
            (first != third).Should().BeTrue();
        }

        [Fact]
        public void HashCodeDistinguishesDifferentData()
        {
            var prefix = new BinaryData(1, 2);
            var extended = new BinaryData(1, 2, 0);
            prefix.GetHashCode().Should().NotBe(extended.GetHashCode());
            // large data exercises the multi-chunk path in GetHashCode
            var largeBytes = new byte[100];
            System.Random.Shared.NextBytes(largeBytes);
            var large = new BinaryData(largeBytes);
            var set = new HashSet<BinaryData> { prefix, extended, large };
            set.Count.Should().Be(3);
        }

        [Fact]
        public void ToStringContainsHashAndSize()
        {
            var binary = new BinaryData(1, 2, 3, 4);
            var text = binary.ToString();
            text.Should().StartWith("Hash:");
            text.Should().Contain("Size:4");
        }
    }
}
