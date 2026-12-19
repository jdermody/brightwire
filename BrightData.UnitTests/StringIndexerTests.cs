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
    public class StringIndexerTests
    {
        [Fact]
        public void DictionaryStringIndexer_AssignsDenseSequentialIndices()
        {
            var indexer = new DictionaryStringIndexer("alpha", "beta");
            indexer.GetIndex("alpha").Should().Be(0u);
            indexer.GetIndex("beta").Should().Be(1u);
            indexer.GetIndex("gamma").Should().Be(2u);
            indexer.GetIndex("ALPHA").Should().Be(0u);     // case insensitive
            indexer.GetIndex(" beta ").Should().Be(1u);    // trimmed
            indexer.Size.Should().Be(3);
            indexer.OrderedStrings.Should().Equal("alpha", "beta", "gamma");
        }

        [Fact]
        public void DictionaryStringIndexer_HandlesSpecialUnicode()
        {
            // regression guard: normalisation into a fixed size stack buffer could return -1 for case expanding characters
            var indexer = new DictionaryStringIndexer();
            var i1 = indexer.GetIndex("\u0130");           // latin capital I with dot above
            indexer.GetIndex("\u0130").Should().Be(i1);    // consistent
            var sharpS = indexer.GetIndex("\u1E9E");       // capital sharp s
            indexer.GetIndex("\u1E9E").Should().Be(sharpS);
            var emoji = indexer.GetIndex("\U0001F600");    // astral plane character
            indexer.GetIndex("\U0001F600").Should().Be(emoji);
            indexer.GetIndex("  StrASSE  ").Should().Be(indexer.GetIndex("strasse"));
        }

        [Fact]
        public void DictionaryStringIndexer_IsThreadSafe()
        {
            // regression: lock free reads raced with locked writes on a plain Dictionary
            var indexer = new DictionaryStringIndexer("seed");
            const int threads = 8;
            const int perThread = 500;
            var observed = new ConcurrentDictionary<string, uint>();
            var errors = new ConcurrentQueue<Exception>();

            Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, _ => {
                try {
                    for (var i = 0; i < perThread; i++) {
                        var key = $"word-{i}";   // shared across threads
                        var index = indexer.GetIndex(key);
                        if (!observed.TryAdd(key, index) && observed[key] != index)
                            errors.Enqueue(new Exception($"Inconsistent index for {key}"));
                        if (indexer.GetIndex(key) != index)
                            errors.Enqueue(new Exception($"Index changed for {key}"));
                    }
                }
                catch (Exception ex) {
                    errors.Enqueue(ex);
                }
            });

            errors.Should().BeEmpty();
            observed.Should().HaveCount(perThread);
            indexer.Size.Should().Be((uint)(perThread + 1));

            // indices are dense - 0..Size-1 each assigned exactly once
            var allIndices = new HashSet<uint>(observed.Values) { indexer.GetIndex("seed") };
            allIndices.Should().HaveCount(perThread + 1);
            for (var i = 0; i <= perThread; i++)
                allIndices.Should().Contain((uint)i);

            indexer.OrderedStrings.Should().HaveCount((int)indexer.Size);
        }

        [Fact]
        public async Task FrozenIndexer_OrderedStringsAreInIndexOrder()
        {
            // regression: OrderedStrings sorted keys alphabetically instead of by index
            var indexer = new DictionaryStringIndexer("zebra", "apple", "mango");
            var path = Path.GetTempFileName();
            try {
                using (var builder = new InMemoryStringTableBuilder(indexer)) {
                    await builder.WriteTo(path);
                }
                var table = await StringTable.Create(path);
                var frozen = table.GetStringIndexer();

                frozen.GetIndex("zebra").Should().Be(0u);
                frozen.GetIndex("apple").Should().Be(1u);
                frozen.GetIndex("mango").Should().Be(2u);
                frozen.OrderedStrings.Should().Equal("zebra", "apple", "mango");   // by index, not alphabetical
            }
            finally {
                File.Delete(path);
            }
        }

        [Fact]
        public async Task FrozenIndexer_HandlesSpecialUnicodeWithoutCrashing()
        {
            var indexer = new DictionaryStringIndexer("alpha");
            var path = Path.GetTempFileName();
            try {
                using (var builder = new InMemoryStringTableBuilder(indexer)) {
                    await builder.WriteTo(path);
                }
                var table = await StringTable.Create(path);
                var frozen = table.GetStringIndexer();

                frozen.GetIndex("\u0130").Should().Be(uint.MaxValue);
                frozen.GetIndex("\U0001F600").Should().Be(uint.MaxValue);
                frozen.GetIndex("  Alpha  ").Should().Be(0u);
            }
            finally {
                File.Delete(path);
            }
        }

        [Fact]
        public async Task OverflowIndexer_NormalizesBeforeLookup()
        {
            // regression: the raw stack buffer (with trailing NUL/garbage) was passed to the underlying indexers,
            // creating NUL suffixed overflow keys such as "gamma\0\0"
            var indexer = new DictionaryStringIndexer("alpha", "banana");
            var path = Path.GetTempFileName();
            try {
                using (var builder = new InMemoryStringTableBuilder(indexer)) {
                    await builder.WriteTo(path);
                }
                var table = await StringTable.Create(path);
                var frozen = table.GetStringIndexer();
                var overflow = new StringIndexerWithOverflow(frozen);

                overflow.GetIndex("alpha").Should().Be(0u);
                overflow.GetIndex(" Banana ").Should().Be(1u);   // base hit despite whitespace
                overflow.AdditionalStringCount.Should().Be(0u);

                var gamma = overflow.GetIndex("gamma");
                overflow.GetIndex(" Gamma ").Should().Be(gamma);  // same normalised string -> same index
                overflow.AdditionalStringCount.Should().Be(1u);
                overflow.AdditionalStrings.Should().Equal("gamma");   // clean key - no NUL suffix
            }
            finally {
                File.Delete(path);
            }
        }

        [Fact]
        public async Task OverflowIndexer_IndicesDoNotCollideWithBase()
        {
            // regression: overflow indices started at 0 and collided with base indices
            var indexer = new DictionaryStringIndexer("alpha", "banana", "apple");
            var path = Path.GetTempFileName();
            try {
                using (var builder = new InMemoryStringTableBuilder(indexer)) {
                    await builder.WriteTo(path);
                }
                var table = await StringTable.Create(path);
                var frozen = table.GetStringIndexer();
                var overflow = new StringIndexerWithOverflow(frozen);

                overflow.Size.Should().Be(3u);
                overflow.GetIndex("alpha").Should().Be(0u);

                var zeta = overflow.GetIndex("zeta");
                var eta = overflow.GetIndex("eta");
                zeta.Should().Be(3u);   // base.Size + 0
                eta.Should().Be(4u);   // base.Size + 1
                overflow.Size.Should().Be(5u);

                // all indices unique and OrderedStrings aligns with index order
                var ordered = overflow.OrderedStrings.ToArray();
                ordered.Should().HaveCount(5);
                for (var i = 0; i < ordered.Length; i++)
                    overflow.GetIndex(ordered[i]).Should().Be((uint)i);
            }
            finally {
                File.Delete(path);
            }
        }

        [Fact]
        public async Task OverflowIndexer_IsThreadSafe()
        {
            var indexer = new DictionaryStringIndexer("alpha", "banana", "apple");
            var path = Path.GetTempFileName();
            try {
                using (var builder = new InMemoryStringTableBuilder(indexer)) {
                    await builder.WriteTo(path);
                }
                var table = await StringTable.Create(path);
                var frozen = table.GetStringIndexer();
                var overflow = new StringIndexerWithOverflow(frozen);

                const int threads = 8;
                const int perThread = 200;
                var observed = new ConcurrentDictionary<string, uint>();
                var errors = new ConcurrentQueue<Exception>();

                Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, t => {
                    try {
                        for (var i = 0; i < perThread; i++) {
                            var key = $"extra-{t}-{i}";
                            var index = overflow.GetIndex(key);
                            if (!observed.TryAdd(key, index) && observed[key] != index)
                                errors.Enqueue(new Exception($"Inconsistent index for {key}"));
                        }
                        if (overflow.GetIndex("alpha") != 0u)
                            errors.Enqueue(new Exception("Base index changed"));
                    }
                    catch (Exception ex) {
                        errors.Enqueue(ex);
                    }
                });

                errors.Should().BeEmpty();
                observed.Should().HaveCount(threads * perThread);
                overflow.AdditionalStringCount.Should().Be((uint)(threads * perThread));

                // overflow indices are unique, above the base range and dense
                var indices = observed.Values.OrderBy(x => x).ToArray();
                indices.Should().Equal(Enumerable.Range(3, threads * perThread).Select(x => (uint)x));
            }
            finally {
                File.Delete(path);
            }
        }
    }
}
