using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using AwesomeAssertions;
using BrightData;
using BrightData.Helper.StringTables;
using Xunit;

namespace BrightData.UnitTests
{
    public class StringTableTests
    {
        [Fact]
        public async Task RoundTrip_PreservesStringsAndOrder()
        {
            var indexer = new DictionaryStringIndexer("alpha", "banana", "apple");
            var path = Path.GetTempFileName();
            try {
                using (var builder = new InMemoryStringTableBuilder(indexer)) {
                    builder.Size.Should().Be(3);
                    builder.GetString(0).Should().Be("alpha");
                    builder.GetUtf8(2).SequenceEqual("apple"u8).Should().BeTrue();
                    builder.GetAll().Should().Equal("alpha", "banana", "apple");
                    await builder.WriteTo(path);
                }

                var table = await StringTable.Create(path);
                table.Size.Should().Be(3);
                table.GetString(0).Should().Be("alpha");
                table.GetString(1).Should().Be("banana");
                table.GetString(2).Should().Be("apple");
                table.GetUtf8(2).SequenceEqual("apple"u8).Should().BeTrue();
                table.GetAll().Should().Equal("alpha", "banana", "apple");

                // re-create from memory
                var fromBytes = StringTable.Create(table.ReadOnlyMemory);
                fromBytes.Size.Should().Be(3);
                fromBytes.GetAll().Should().Equal("alpha", "banana", "apple");
            }
            finally {
                File.Delete(path);
            }
        }

        [Fact]
        public void BuilderGetAll_DoesNotCrashOnStringsShorterThanMaxSize()
        {
            // regression: GetAll sliced with [..maxStringSize], which threw ArgumentOutOfRangeException for strings shorter than maxStringSize
            using var builder = new InMemoryStringTableBuilder(new DictionaryStringIndexer("hi", "there"));
            builder.GetAll().Should().Equal("hi", "there");
            builder.GetAll(1024).Should().Equal("hi", "there");
            builder.GetAll(2).Should().Equal("hi", "th");
            builder.GetAll(1).Should().Equal("h", "t");
            builder.GetAll(0).Should().Equal("", "");
            builder.GetAll(-1).Should().Equal("", "");
        }

        [Fact]
        public void BuilderGetAll_TruncatesOnCharacterBoundaries()
        {
            // 'a' (1 byte) + 'e-acute' (2 bytes) + emoji (4 bytes) + 'z' (1 byte) = 8 bytes
            var multiByte = "a\u00E9\U0001F600z";
            using var builder = new InMemoryStringTableBuilder(new DictionaryStringIndexer(multiByte), 64);
            builder.GetUtf8(0).Length.Should().Be(8);

            builder.GetAll(1)[0].Should().Be("a");
            builder.GetAll(2)[0].Should().Be("a");            // the 2-byte char straddles the cut -> excluded
            builder.GetAll(3)[0].Should().Be("a\u00E9");      // 'a' + 2-byte char fits exactly
            builder.GetAll(5)[0].Should().Be("a\u00E9");      // the 4-byte char straddles the cut -> excluded
            builder.GetAll(6)[0].Should().Be("a\u00E9");      // the 4-byte char still straddles -> excluded
            builder.GetAll(7)[0].Should().Be("a\u00E9\U0001F600");   // the 4-byte char now fits entirely
            builder.GetAll(8)[0].Should().Be(multiByte);      // everything fits
        }

        [Fact]
        public async Task StringTableGetAll_RespectsMaxStringSize()
        {
            // regression: maxStringSize was ignored entirely
            var longString = new string('y', 1500);
            var indexer = new DictionaryStringIndexer("short", longString);
            var path = Path.GetTempFileName();
            try {
                using (var builder = new InMemoryStringTableBuilder(indexer, 2048)) {
                    await builder.WriteTo(path);
                }
                var table = await StringTable.Create(path);

                var all = table.GetAll(100);
                all[0].Should().Be("short");
                all[1].Should().Be(new string('y', 100));

                table.GetAll()[1].Should().HaveLength(1024);   // default cap
                table.GetAll(0).Should().Equal("", "");
            }
            finally {
                File.Delete(path);
            }
        }

        [Fact]
        public void Builder_ThrowsArgumentExceptionOnOversizedShortString()
        {
            // regression: the error path used str[..32], which threw ArgumentOutOfRangeException for strings shorter than 32 characters
            var ex = Assert.Throws<ArgumentException>(
                () => new InMemoryStringTableBuilder(new DictionaryStringIndexer("hello"), 3));
            ex.Message.Should().Contain("too large");
        }

        [Fact]
        public void Builder_ThrowsArgumentExceptionOnOversizedLongString()
        {
            var longString = new string('x', 100);
            var ex = Assert.Throws<ArgumentException>(
                () => new InMemoryStringTableBuilder(new DictionaryStringIndexer(longString), 10));
            ex.Message.Should().Contain(new string('x', 32));
        }

        [Fact]
        public async Task GetStringIndexer_Dictionary_ResolvesCaseInsensitively()
        {
            var indexer = new DictionaryStringIndexer("alpha", "banana", "apple");
            var path = Path.GetTempFileName();
            try {
                using (var builder = new InMemoryStringTableBuilder(indexer)) {
                    await builder.WriteTo(path);
                }
                var table = await StringTable.Create(path);

                // regression: this method returned Task<IIndexStrings> despite doing fully synchronous work
                IIndexStrings frozen = table.GetStringIndexer();
                frozen.Size.Should().Be(3);
                frozen.GetIndex("alpha").Should().Be(0u);
                frozen.GetIndex("  BANANA ").Should().Be(1u);
                frozen.GetIndex("cherry").Should().Be(uint.MaxValue);
                frozen.OrderedStrings.Should().Equal("alpha", "banana", "apple");
            }
            finally {
                File.Delete(path);
            }
        }

        [Fact]
        public async Task GetStringIndexer_Trie_ResolvesAndCachesPrefixes()
        {
            var indexer = new DictionaryStringIndexer("alpha", "banana", "apple");
            var path = Path.GetTempFileName();
            try {
                using (var builder = new InMemoryStringTableBuilder(indexer)) {
                    await builder.WriteTo(path);
                }
                var table = await StringTable.Create(path);
                var trie = table.GetStringIndexer(StringIndexType.Trie);

                // repeated lookups exercise the prefix shortcut cache
                for (var round = 0; round < 3; round++) {
                    trie.GetIndex("alpha").Should().Be(0u);
                    trie.GetIndex("APPLE").Should().Be(2u);
                    trie.GetIndex("banana").Should().Be(1u);
                    trie.GetIndex("missing").Should().Be(uint.MaxValue);
                }
            }
            finally {
                File.Delete(path);
            }
        }

        [Fact]
        public async Task GetStringIndexer_Tokenized_ResolvesIndexedStrings()
        {
            var indexer = new DictionaryStringIndexer("alpha", "banana");
            var path = Path.GetTempFileName();
            try {
                using (var builder = new InMemoryStringTableBuilder(indexer)) {
                    await builder.WriteTo(path);
                }
                var table = await StringTable.Create(path);
                var tokenized = table.GetStringIndexer(static (ReadOnlySpan<char> s) =>
                {
                    var tokens = new int[s.Length];
                    for (var i = 0; i < s.Length; i++)
                        tokens[i] = s[i];
                    return tokens;
                });

                tokenized.Size.Should().Be(2);
                tokenized.GetIndex("alpha".AsSpan()).Should().Be(0u);
                tokenized.GetIndex("banana".AsSpan()).Should().Be(1u);
                tokenized.GetIndex("cherry".AsSpan()).Should().Be(uint.MaxValue);
            }
            finally {
                File.Delete(path);
            }
        }

        [Fact]
        public async Task GetStringIndexer_DoesNotThrowOnStringsLargerThanMaxStringSize()
        {
            // regression: decoding table strings longer than maxStringSize threw a confusing ArgumentException from Encoding.GetChars
            var longString = new string('z', 1500);
            var indexer = new DictionaryStringIndexer("alpha", longString);
            var path = Path.GetTempFileName();
            try {
                using (var builder = new InMemoryStringTableBuilder(indexer, 2048)) {
                    await builder.WriteTo(path);
                }
                var table = await StringTable.Create(path);

                // decode buffers are grown automatically, so the full strings remain resolvable
                var frozen = table.GetStringIndexer(StringIndexType.Dictionary);
                frozen.Size.Should().Be(2);
                frozen.GetIndex("alpha").Should().Be(0u);
                frozen.GetIndex(longString).Should().Be(1u);
                frozen.GetIndex(new string('z', 1024)).Should().Be(uint.MaxValue);

                var trie = table.GetStringIndexer(StringIndexType.Trie);
                trie.Size.Should().Be(2);
                trie.GetIndex("alpha").Should().Be(0u);
                trie.GetIndex(longString).Should().Be(1u);

                var tokenized = table.GetStringIndexer(static (ReadOnlySpan<char> s) =>
                {
                    var tokens = new int[s.Length];
                    for (var i = 0; i < s.Length; i++)
                        tokens[i] = s[i];
                    return tokens;
                });
                tokenized.GetIndex("alpha".AsSpan()).Should().Be(0u);
                tokenized.GetIndex(longString.AsSpan()).Should().Be(1u);
            }
            finally {
                File.Delete(path);
            }
        }

        [Fact]
        public void TruncateUtf8_NeverSplitsCharacters()
        {
            var utf8 = "a\u00E9\U0001F600z"u8.ToArray();   // 1 + 2 + 4 + 1 = 8 bytes
            StringTablesHelper.TruncateUtf8(utf8, 100).Length.Should().Be(8);
            StringTablesHelper.TruncateUtf8(utf8, 8).Length.Should().Be(8);
            StringTablesHelper.TruncateUtf8(utf8, 0).Length.Should().Be(0);
            StringTablesHelper.TruncateUtf8(utf8, -5).Length.Should().Be(0);
            StringTablesHelper.TruncateUtf8(utf8, 1).SequenceEqual("a"u8).Should().BeTrue();
            StringTablesHelper.TruncateUtf8(utf8, 2).Length.Should().Be(1);    // the 2-byte char straddles -> excluded
            StringTablesHelper.TruncateUtf8(utf8, 3).Length.Should().Be(3);    // 'a' + 2-byte char fits exactly
            StringTablesHelper.TruncateUtf8(utf8, 5).Length.Should().Be(3);    // the 4-byte char straddles -> excluded
            Encoding.UTF8.GetString(StringTablesHelper.TruncateUtf8(utf8, 5)).Should().Be("a\u00E9");
        }
    }
}
