using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using BrightData;
using BrightData.Helper.StringTables;
using Xunit;

namespace BrightData.UnitTests
{
    public class UniqueStringTrieTests
    {
        [Fact]
        public void Build_TryGetIndex_Search_Complete()
        {
            var builder = new UniqueIndexedStringTrie<char>.Builder();
            builder.Add("abcdef".AsSpan(), 0);
            builder.Add("abcxyz".AsSpan(), 1);
            builder.Add("abc".AsSpan(), 2);
            var trie = builder.Build();

            trie.TryGetIndex("abcdef".AsSpan(), out var r0).Should().BeTrue();
            r0.Should().Be(0u);
            trie.TryGetIndex("abcxyz".AsSpan(), out var r1).Should().BeTrue();
            r1.Should().Be(1u);
            trie.TryGetIndex("abc".AsSpan(), out var r2).Should().BeTrue();
            r2.Should().Be(2u);
            trie.TryGetIndex("abcdefg".AsSpan(), out _).Should().BeFalse();

            // repeated lookups exercise the prefix shortcut cache
            for (var round = 0; round < 3; round++) {
                trie.TryGetIndex("abcdef".AsSpan(), out var r3).Should().BeTrue();
                r3.Should().Be(0u);
                trie.TryGetIndex("abcxyz".AsSpan(), out var r4).Should().BeTrue();
                r4.Should().Be(1u);
                trie.TryGetIndex("ab".AsSpan(), out _).Should().BeFalse();
            }

            trie.Search("abc".AsSpan()).Should().BeEquivalentTo(new uint[] { 2, 1, 0 });

            var completions = trie.Complete("abc".AsSpan());
            completions.Should().HaveCount(3);
            completions.Select(c => c.Index).Should().BeEquivalentTo(new uint[] { 2, 1, 0 });
            completions.Select(c => new string(c.Item)).Should().BeEquivalentTo(new[] { "abc", "abcxyz", "abcdef" });
        }

        [Fact]
        public void EmptyTrie_BuildsAndLookupsFail()
        {
            var trie = new UniqueIndexedStringTrie<char>.Builder().Build();
            trie.DataAsBytes.Length.Should().Be(0);
            trie.TryGetIndex("a".AsSpan(), out _).Should().BeFalse();
            trie.Search("a".AsSpan()).Should().BeEmpty();
            trie.Complete("a".AsSpan()).Should().BeEmpty();
        }

        [Fact]
        public void FixedSizePrefixArray_ToStringShowsContents()
        {
            // regression: ToString returned the span type name instead of the prefix contents
            var prefix = new UniqueIndexedStringTrie<char>.FixedSizePrefixArray("abcde".AsSpan());
            prefix.ToString().Should().Be("abcde");

            var same = new UniqueIndexedStringTrie<char>.FixedSizePrefixArray("abcde".AsSpan());
            prefix.ToString().Should().Be(same.ToString());
            prefix.GetHashCode().Should().Be(same.GetHashCode());

            var numeric = new UniqueIndexedStringTrie<int>.FixedSizePrefixArray(new int[] { 1, 2, 3, 4, 5 });
            numeric.ToString().Should().Be("1, 2, 3, 4, 5");
        }

        [Fact]
        public async Task Trie_CanBeSavedAndLoaded()
        {
            var builder = new UniqueIndexedStringTrie<char>.Builder();
            builder.Add("saved".AsSpan(), 0);
            builder.Add("saving".AsSpan(), 1);
            var trie = builder.Build();

            var path = Path.GetTempFileName();
            try {
                await File.WriteAllBytesAsync(path, trie.DataAsBytes.ToArray());
                var loaded = await UniqueIndexedStringTrie<char>.Load(path);
                loaded.TryGetIndex("saved".AsSpan(), out var r0).Should().BeTrue();
                r0.Should().Be(0u);
                loaded.TryGetIndex("saving".AsSpan(), out var r1).Should().BeTrue();
                r1.Should().Be(1u);
                loaded.TryGetIndex("sav".AsSpan(), out _).Should().BeFalse();
                loaded.Search("sav".AsSpan()).Should().BeEquivalentTo(new uint[] { 0, 1 });
            }
            finally {
                File.Delete(path);
            }
        }

        [Fact]
        public async Task TrieIndexer_IsThreadSafe()
        {
            // regression: the prefix shortcut cache was a plain Dictionary mutated (Add) during concurrent lookups,
            // which could corrupt state or throw on duplicate keys
            var words = new string[200];
            for (var i = 0; i < words.Length; i++)
                words[i] = $"shared-prefix-word-{i:D3}";   // all share the same 5 character prefix

            var indexer = new DictionaryStringIndexer(words);
            var expected = new Dictionary<string, uint>(words.Length);
            foreach (var word in words)
                expected[word] = indexer.GetIndex(word);

            var path = Path.GetTempFileName();
            try {
                using (var builder = new InMemoryStringTableBuilder(indexer)) {
                    await builder.WriteTo(path);
                }
                var table = await StringTable.Create(path);
                var trie = table.GetStringIndexer(StringIndexType.Trie);

                var errors = new ConcurrentQueue<Exception>();
                Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 16 }, t => {
                    try {
                        for (var round = 0; round < 25; round++) {
                            foreach (var word in words) {
                                var index = trie.GetIndex(word);
                                if (index != expected[word])
                                    errors.Enqueue(new Exception($"Wrong index for {word}: {index} != {expected[word]}"));
                            }
                            if (trie.GetIndex($"nonexistent-{t}-{round}") != uint.MaxValue)
                                errors.Enqueue(new Exception("Miss did not return uint.MaxValue"));
                        }
                    }
                    catch (Exception ex) {
                        errors.Enqueue(ex);
                    }
                });

                errors.Should().BeEmpty();
                trie.Size.Should().Be((uint)words.Length);
            }
            finally {
                File.Delete(path);
            }
        }
    }
}
