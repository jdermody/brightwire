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
    public class WeightedIndexTests : UnitTestBase
    {
        [Fact]
        public void Inequality()
        {
            var first = WeightedIndexList.Create((0, 1f), (1, 2f), (2, 3f));
            var second = WeightedIndexList.Create((0, 1.1f), (1, 2.1f), (2, 3.1f));
            first.Equals(second).Should().BeFalse();
        }

        [Fact]
        public void ToXml()
        {
            // regression - the xml writer must be flushed before the string builder is read,
            // otherwise the buffered xml is lost and an empty string is returned
            var xml = WeightedIndexList.Create((0, 1f), (1, 2f)).ToXml();
            xml.Should().Be("<weighted-index-list>0:1|1:2</weighted-index-list>");
        }

        [Fact]
        public void Equality()
        {
            var first = WeightedIndexList.Create((0, 1f), (1, 2f), (2, 3f));
            var second = WeightedIndexList.Create((0, 1f), (1, 2f), (2, 3f));
            first.Equals(second).Should().BeTrue();
            var set = new HashSet<WeightedIndexList> {
                first, second
            };
            set.Count.Should().Be(1);
        }

        [Fact]
        public void MergeSum()
        {
            var first = WeightedIndexList.Create((0, 0.5f), (1, 0.5f));
            var second = WeightedIndexList.Create((1, 0.5f), (2, 0.5f));
            var merged = WeightedIndexList.Merge([first, second], AggregationType.Sum);

            merged.Size.Should().Be(3);
            merged.Indices.Single(i => i.Index == 1).Weight.Should().Be(1.0f);
        }

        [Fact]
        public void MergeAverage()
        {
            var first = WeightedIndexList.Create((0, 0.5f), (1, 0.5f));
            var second = WeightedIndexList.Create((1, 0.5f), (2, 0.5f));
            var merged = WeightedIndexList.Merge([first, second], mergeOperation:AggregationType.Average);

            merged.Size.Should().Be(3);
            merged.Indices.Single(i => i.Index == 1).Weight.Should().Be(0.5f);
        }

        [Fact]
        public void MergeMax()
        {
            var first = WeightedIndexList.Create((0, 0.5f), (1, 1.5f));
            var second = WeightedIndexList.Create((1, 2.5f), (2, 0.5f));
            var merged = WeightedIndexList.Merge([first, second], AggregationType.Max);

            merged.Size.Should().Be(3);
            merged.Indices.Single(i => i.Index == 1).Weight.Should().Be(2.5f);
        }

        [Fact]
        public void Serialisation()
        {
            var first = WeightedIndexList.Create((0, 0.5f), (1, 1.5f), (2, 2.5f));
            var data = first.GetData();
            var reader = new BinaryReader(new MemoryStream(data));
            var second = _context.CreateWeightedIndexList(reader);
            first.Should().BeEquivalentTo(second);
        }

        [Fact]
        public void Serialisation2()
        {
            var first = WeightedIndexList.Create((0, 0.5f), (1, 1.5f), (2, 2.5f));
            var data = first.GetData();
            var reader = new BinaryReader(new MemoryStream(data));
            var second = GenericActivator.CreateUninitialized<WeightedIndexList>();
            second.Initialize(_context, reader);
            first.Should().BeEquivalentTo(second);
        }

        [Fact]
        public void ToIndexList()
        {
            var first = WeightedIndexList.Create((0, 0.5f), (1, 1.5f), (2, 2.5f));
            first.AsIndexList().Should().BeEquivalentTo(IndexList.Create(0, 1, 2));
        }

        [Fact]
        public void Dot()
        {
            var first = WeightedIndexList.Create((0, 1f), (1, 2f), (2, 3f));
            var second = WeightedIndexList.Create((0, 1f), (1, 2f), (2, 3f));
            first.Dot(second).Should().Be(14);
        }

        [Fact]
        public void Magnitude()
        {
            var first = WeightedIndexList.Create((0, 2f));
            first.Magnitude.Should().Be(2);
        }

        [Fact]
        public void Max()
        {
            var first = WeightedIndexList.Create((0, 2f), (1, 3f));
            first.GetMaxWeight().Should().Be(3f);
        }

        [Fact]
        public void JaccardSimilarity()
        {
            var first = WeightedIndexList.Create((0, 1f), (1, 2f), (2, 3f));
            var second = WeightedIndexList.Create((0, 1f), (1, 2f), (2, 3f));
            var similarity = first.JaccardSimilarity(second);
            similarity.Should().Be(1);
        }

        [Fact]
        public void AsDense()
        {
            var first = WeightedIndexList.Create((0, 1f), (1, 2f), (2, 3f));
            var vector = first.AsDense();
            vector[0].Should().Be(1f);
            vector[1].Should().Be(2f);
            vector[2].Should().Be(3f);
        }

        static IEnumerable<uint> GetStringIndices(IEnumerable<string> words, Dictionary<string, uint> stringTable)
        {
            foreach (var word in words) {
                if (!stringTable.TryGetValue(word, out var index))
                    stringTable.Add(word, index = (uint)stringTable.Count);
                yield return index;
            }
        }

        static WeightedIndexList GetWordCount(IEnumerable<string> words, Dictionary<string, uint> stringTable)
        {
            return WeightedIndexList.Create(GetStringIndices(words, stringTable).GroupBy(w => w).Select(g => new WeightedIndexList.Item(g.Key, g.Count())));
        }

        WeightedIndexListWithLabel<string>[] GetSampleDocuments()
        {
            var stringTable = new Dictionary<string, uint>();
            return [
                new("Document 1", GetWordCount([ "it", "is", "going", "to", "rain", "today" ], stringTable)),
                new("Document 2", GetWordCount([ "today", "i", "am", "not", "going", "outside" ], stringTable)),
                new("Document 3", GetWordCount([ "i", "am", "going", "to", "watch", "the", "season", "premiere" ], stringTable))
            ];
        }

        [Fact]
        public void TfIdf()
        {
            var documents = GetSampleDocuments();
            foreach (var (_, weightedTerms) in documents.TfIdf()) {
                // check that each index is positive
                weightedTerms.Indices.Where(i => i.Weight <= 0).Should().BeEmpty();
            }
        }

        [Fact]
        public void Bm25Plus()
        {
            var documents = GetSampleDocuments();
            foreach (var (_, weightedTerms) in documents.Bm25Plus()) {
                // check that each index is positive
                weightedTerms.Indices.Where(i => i.Weight <= 0).Should().BeEmpty();
            }
        }

        [Fact]
        public void MergeIsCanonicalAndSorted()
        {
            var first = WeightedIndexList.Create((2, 1f), (0, 2f));
            var second = WeightedIndexList.Create((0, 2f), (2, 1f));

            // same contents in different insertion orders produce equal, sorted lists
            first.Should().Be(second);
            first.AsSpan().ToArray().Should().Equal(
                new WeightedIndexList.Item(0, 2f),
                new WeightedIndexList.Item(2, 1f)
            );
        }

        [Fact]
        public void MergeSpanAndEnumerableAgree()
        {
            WeightedIndexList.Item[] items = [new(1, 1f), new(0, 2f), new(1, 3f)];

            var fromSpan = WeightedIndexList.Merge(items.AsSpan());
            var fromEnumerable = WeightedIndexList.Merge((IEnumerable<WeightedIndexList.Item>)items);

            fromSpan.Should().Be(fromEnumerable);
            fromSpan.Size.Should().Be(2);
            fromSpan.Indices.Single(i => i.Index == 1).Weight.Should().Be(4f);
        }

        [Fact]
        public void DotHandlesDuplicateIndices()
        {
            var withDuplicates = new WeightedIndexList([
                new WeightedIndexList.Item(0, 1f),
                new WeightedIndexList.Item(0, 2f),
                new WeightedIndexList.Item(1, 3f),
            ]);
            var other = WeightedIndexList.Create((0, 4f), (1, 5f));

            // duplicates in the argument are summed: (1 + 2) * 4 + 3 * 5 = 27
            withDuplicates.Dot(other).Should().Be(27f);
            // duplicates in the receiver contribute per item: 4 * 1 + 4 * 2 + 5 * 3 = 27
            other.Dot(withDuplicates).Should().Be(27f);
        }

        [Fact]
        public void AsDenseHandlesDuplicatesAndMaxIndex()
        {
            var withDuplicates = new WeightedIndexList([
                new WeightedIndexList.Item(0, 1f),
                new WeightedIndexList.Item(0, 2f),
                new WeightedIndexList.Item(5, 3f),
            ]);

            var vector = withDuplicates.AsDense();
            vector.Size.Should().Be(6);
            vector[0].Should().Be(3f); // duplicates summed
            vector[5].Should().Be(3f);

            var capped = withDuplicates.AsDense(2);
            capped.Size.Should().Be(3); // maxIndex is inclusive
            capped[0].Should().Be(3f);
            capped[1].Should().Be(0f);
            capped[2].Should().Be(0f);

            WeightedIndexList.Empty.AsDense().Size.Should().Be(0);
            WeightedIndexList.Empty.AsDense(3).Size.Should().Be(4);
        }

        [Fact]
        public void CosineSimilarityGuardsZeroMagnitude()
        {
            var first = WeightedIndexList.Create((0, 1f), (1, 2f));

            first.CosineSimilarity(WeightedIndexList.Empty).Should().Be(0f);
            WeightedIndexList.Empty.CosineSimilarity(first).Should().Be(0f);
            WeightedIndexList.Empty.CosineSimilarity(WeightedIndexList.Empty).Should().Be(0f);

            ((float?)first.CosineSimilarity(first)).Should().BeApproximately(1f, 1e-6f);
        }

        [Fact]
        public void EuclideanDistance()
        {
            var first = WeightedIndexList.Create((0, 3f), (1, 4f));
            first.EuclideanDistance(WeightedIndexList.Create((0, 0f), (1, 0f))).Should().Be(5f);

            // indices missing from one side contribute their full weight
            ((float?)first.EuclideanDistance(WeightedIndexList.Create((1, 2f))))
                .Should().BeApproximately(MathF.Sqrt(13f), 1e-5f);

            // duplicates are summed rather than overwritten
            var withDuplicates = new WeightedIndexList([
                new WeightedIndexList.Item(0, 1f),
                new WeightedIndexList.Item(0, 2f),
            ]);
            withDuplicates.EuclideanDistance(WeightedIndexList.Create((0, 0f))).Should().Be(3f);

            first.EuclideanDistance(first).Should().Be(0f);
        }

        [Fact]
        public void JaccardSimilarityUsesWeightedMinMax()
        {
            var first = WeightedIndexList.Create((0, 1f), (1, 2f));
            var second = WeightedIndexList.Create((0, 2f), (1, 1f));

            // min: 1 + 1 = 2; max: 2 + 2 = 4
            ((float?)first.JaccardSimilarity(second)).Should().BeApproximately(0.5f, 1e-6f);

            // disjoint lists share nothing
            first.JaccardSimilarity(WeightedIndexList.Create((2, 5f))).Should().Be(0f);

            // empty lists yield 0 rather than NaN
            WeightedIndexList.Empty.JaccardSimilarity(first).Should().Be(0f);
            first.JaccardSimilarity(WeightedIndexList.Empty).Should().Be(0f);
        }

        [Fact]
        public void UniqueAggregatesAndSorts()
        {
            var list = new WeightedIndexList([
                new WeightedIndexList.Item(2, 1f),
                new WeightedIndexList.Item(0, 2f),
                new WeightedIndexList.Item(2, 3f),
                new WeightedIndexList.Item(1, 4f),
            ]);

            list.Unique(AggregationType.Sum).AsSpan().ToArray().Should().Equal(
                new WeightedIndexList.Item(0, 2f),
                new WeightedIndexList.Item(1, 4f),
                new WeightedIndexList.Item(2, 4f)
            );

            list.Unique(AggregationType.Max).Indices.Single(i => i.Index == 2).Weight.Should().Be(3f);
            list.Unique(AggregationType.Average).Indices.Single(i => i.Index == 2).Weight.Should().Be(2f);
            list.Unique(AggregationType.Min).Indices.Single(i => i.Index == 2).Weight.Should().Be(1f);
        }

        [Fact]
        public void MaxWeightGuardsEmptyList()
        {
            float max;
            WeightedIndexList.Empty.TryGetMaxWeight(out max).Should().BeFalse();
            float.IsNaN(WeightedIndexList.Empty.GetMaxWeight()).Should().BeTrue();

            var list = WeightedIndexList.Create((0, 2f), (1, 5f), (2, 3f));
            list.TryGetMaxWeight(out max).Should().BeTrue();
            max.Should().Be(5f);
        }

        [Fact]
        public void ItemEqualityIsExactAndHashConsistent()
        {
            var a = new WeightedIndexList.Item(1, 2f);
            var b = new WeightedIndexList.Item(1, 2f);
            a.Equals(b).Should().BeTrue();
            a.GetHashCode().Should().Be(b.GetHashCode());

            // distinct float values within the old epsilon are no longer conflated
            new WeightedIndexList.Item(1, 1e-9f).Equals(new WeightedIndexList.Item(1, 1.5e-9f)).Should().BeFalse();

            // negative and positive zero compare equal and hash alike
            var negZero = new WeightedIndexList.Item(0, -0f);
            var posZero = new WeightedIndexList.Item(0, 0f);
            negZero.Equals(posZero).Should().BeTrue();
            negZero.GetHashCode().Should().Be(posZero.GetHashCode());

            var set = new HashSet<WeightedIndexList.Item> { a, b };
            set.Count.Should().Be(1);
        }

        [Fact]
        public void ItemIteratorSentinelAndEnumeration()
        {
            var list = WeightedIndexList.Create((0, 1f), (2, 3f));

            var items = new List<WeightedIndexList.Item>();
            foreach (var item in list)
                items.Add(item);
            items.Should().Equal(
                new WeightedIndexList.Item(0, 1f),
                new WeightedIndexList.Item(2, 3f)
            );

            var enumerator = list.GetEnumerator();

            // before the first MoveNext a default item is returned, never a null reference
            var before = enumerator.Current;
            before.Index.Should().Be(0u);
            before.Weight.Should().Be(0f);

            enumerator.MoveNext().Should().BeTrue();
            enumerator.Current.Index.Should().Be(0u);
            enumerator.MoveNext().Should().BeTrue();
            enumerator.Current.Index.Should().Be(2u);
            enumerator.MoveNext().Should().BeFalse();

            var after = enumerator.Current;
            after.Index.Should().Be(0u);
            after.Weight.Should().Be(0f);
        }

        [Fact]
        public void ConstructorCopiesArrayDefensively()
        {
            var items = new WeightedIndexList.Item[] { new(0, 1f) };
            var list = new WeightedIndexList(items);
            items[0] = new(9, 9f);
            list.AsSpan()[0].Index.Should().Be(0u);
        }

        [Fact]
        public void SerialisationOfEmptyList()
        {
            var data = WeightedIndexList.Empty.GetData();
            var reader = new BinaryReader(new MemoryStream(data));
            var list = _context.CreateWeightedIndexList(reader);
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
            var list = GenericActivator.CreateUninitialized<WeightedIndexList>();
            Assert.Throws<InvalidDataException>(() => list.Initialize(_context, reader));
        }
    }
}
