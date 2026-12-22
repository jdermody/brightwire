using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BrightData.Helper;
using BrightData.Types;
using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    public class IndexListTests : UnitTestBase
    {
        [Fact]
        public void Merge()
        {
            var first = IndexList.Create(1, 2, 3);
            var second = IndexList.Create(2, 3, 4);
            var merged = IndexList.Merge([first, second]);
            merged.Size.Should().Be(4);
        }

        [Fact]
        public void ToXml()
        {
            // regression - the xml writer must be flushed before the string builder is read,
            // otherwise the buffered xml is lost and an empty string is returned
            var xml = IndexList.Create(1, 2, 3).ToXml();
            xml.Should().Be("<index-list>1|2|3</index-list>");
        }

        [Fact]
        public void Inequality()
        {
            var first = IndexList.Create(1, 2, 3);
            var second = IndexList.Create(2, 3, 4);
            first.Equals(second).Should().BeFalse();
        }

        [Fact]
        public void Equality()
        {
            var first = IndexList.Create(1, 2, 3);
            var second = IndexList.Create(1, 2, 3);
            first.Equals(second).Should().BeTrue();
            var set = new HashSet<IndexList> {
                first, second
            };
            set.Count.Should().Be(1);
        }

        [Fact]
        public void Serialisation()
        {
            var first = IndexList.Create(1, 2, 3);
            var data = first.GetData();
            var reader = new BinaryReader(new MemoryStream(data));
            var second = _context.CreateIndexList(reader);
            second.Should().BeEquivalentTo(first);
        }

        [Fact]
        public void JaccardSimilarity()
        {
            var first = IndexList.Create(1, 2, 3);
            var second = IndexList.Create(1, 2, 3);
            var similarity = first.JaccardSimilarity(second);
            similarity.Should().Be(1);
        }

        [Fact]
        public void Serialisation2()
        {
            var first = IndexList.Create(1, 2, 3);
            var data = first.GetData();
            var reader = new BinaryReader(new MemoryStream(data));
            var second = GenericActivator.CreateUninitialized<IndexList>();
            second.Initialize(_context, reader);
            second.Should().BeEquivalentTo(first);
        }

        [Fact]
        public void ToDense()
        {
            var first = IndexList.Create(1, 2, 3);
            var vector = first.AsDense();
            vector.Size.Should().Be(4);

            vector[0].Should().Be(0f);
            vector[3].Should().Be(1f);
        }

        [Fact]
        public void ToDenseWithMaxIndex()
        {
            var first = IndexList.Create(1, 2, 5);
            var vector = first.AsDense(2);
            vector.Size.Should().Be(3); // maxIndex is inclusive
            vector[0].Should().Be(0f);
            vector[1].Should().Be(1f);
            vector[2].Should().Be(1f); // index 5 is excluded by maxIndex

            IndexList.Empty.AsDense(3).Size.Should().Be(4);
            IndexList.Empty.AsDense().Size.Should().Be(0);
        }

        [Fact]
        public void OverlapSimilarity()
        {
            var first = IndexList.Create(1, 2, 3);
            var second = IndexList.Create(2, 3, 4);
            ((float?)first.OverlapSimilarity(second)).Should().BeApproximately(2f / 3f, 1e-6f);
            first.OverlapSimilarity(first).Should().Be(1f);

            // empty lists yield 0 rather than NaN
            IndexList.Empty.OverlapSimilarity(IndexList.Empty).Should().Be(0f);
            IndexList.Empty.OverlapSimilarity(first).Should().Be(0f);

            // duplicate indices in the other list do not inflate the ratio
            var duplicate = new IndexList(new uint[] { 2, 2, 3, 9 });
            ((float?)first.OverlapSimilarity(duplicate)).Should().BeApproximately(2f / 3f, 1e-6f);
        }

        [Fact]
        public void HasIndex()
        {
            var first = IndexList.Create(1, 2, 3);
            first.HasIndex(2).Should().BeTrue();
            first.HasIndex(4).Should().BeFalse();
            IndexList.Empty.HasIndex(0).Should().BeFalse();
        }

        [Fact]
        public void MergeDeduplicates()
        {
            var first = IndexList.Create(1, 2, 3);
            var second = IndexList.Create(3, 4);
            var merged = IndexList.Merge([first, second]);
            merged.AsSpan().ToArray().Should().Equal(1u, 2u, 3u, 4u);
        }

        [Fact]
        public void ConstructorCopiesArrayDefensively()
        {
            var indices = new uint[] { 1, 2, 3 };
            var list = IndexList.Create(indices);
            indices[0] = 99;
            list.AsSpan()[0].Should().Be(1u);
        }

        [Fact]
        public void ItemIteratorEnumeratesAndSentinelsWhenExhausted()
        {
            var list = IndexList.Create(1, 2, 3);
            var values = new List<uint>();
            foreach (var value in list)
                values.Add(value);
            values.Should().Equal(1u, 2u, 3u);

            var enumerator = list.GetEnumerator();
            enumerator.Current.Should().Be(uint.MaxValue);
            enumerator.MoveNext().Should().BeTrue();
            enumerator.Current.Should().Be(1u);
            while (enumerator.MoveNext()) { }
            enumerator.Current.Should().Be(uint.MaxValue);
        }

        [Fact]
        public void AsWeightedIndexListRoundTrips()
        {
            var list = IndexList.Create(1, 2, 3);
            var weighted = list.AsWeightedIndexList();
            weighted.Size.Should().Be(3);
            weighted.AsIndexList().Should().Be(list);
        }

        [Fact]
        public void SerialisationOfEmptyList()
        {
            var data = IndexList.Empty.GetData();
            var reader = new BinaryReader(new MemoryStream(data));
            var list = _context.CreateIndexList(reader);
            list.Size.Should().Be(0);
        }

        [Fact]
        public void InitialiseRejectsNegativeLength()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(-1);
            writer.Flush();
            stream.Position = 0;
            var reader = new BinaryReader(stream);
            var list = GenericActivator.CreateUninitialized<IndexList>();
            Assert.Throws<InvalidDataException>(() => list.Initialize(_context, reader));
        }
    }
}
