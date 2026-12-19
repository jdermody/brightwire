using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace BrightData.Helper.StringTables
{
    /// <summary>
    /// Indexes strings in memory using a dictionary
    /// </summary>
    /// <remarks>
    /// Thread safe - lookups are lock free (using a <see cref="ConcurrentDictionary{TKey,TValue}"/> alternate lookup) and 
    /// index assignment for new strings is serialised under a lock so that indices remain dense
    /// </remarks>
    public class DictionaryStringIndexer : IIndexStrings
    {
        readonly ConcurrentDictionary<string, uint> _index = new();
        readonly Lock _lock = new();

        /// <summary>
        /// Creates a string indexer
        /// </summary>
        /// <param name="strings">Initial strings in table</param>
        public DictionaryStringIndexer(params string[] strings)
        {
            foreach (var str in strings)
                GetIndex(str);
        }

        /// <summary>
        /// Returns the index of a string (creates it if not already in table)
        /// </summary>
        /// <param name="str">String to search</param>
        /// <returns>String index</returns>
        [SkipLocalsInit]
        public uint GetIndex(ReadOnlySpan<char> str)
        {
            // convert to lowercase
            Span<char> temp = stackalloc char[str.Length];
            var size = str.Trim().ToLowerInvariant(temp);

            if (size >= 0)
                return GetOrAddIndex(temp[..size]);

            // lowercasing expanded past the stack buffer (rare special casing) - fall back to the heap
            return GetOrAddIndex(str.Trim().ToString().ToLowerInvariant());
        }

        uint GetOrAddIndex(ReadOnlySpan<char> lowerStr)
        {
            // fast path - lock free read
            var lookup = _index.GetAlternateLookup<ReadOnlySpan<char>>();
            if (lookup.TryGetValue(lowerStr, out var ret))
                return ret;

            // slow path - serialise index assignment under a lock so that indices remain dense
            lock (_lock) {
                if (lookup.TryGetValue(lowerStr, out ret))
                    return ret;
                if (!lookup.TryAdd(lowerStr, ret = (uint)_index.Count))
                    throw new ArgumentException($"Not able to add {new string(lowerStr)} to dictionary");
                return ret;
            }
        }

        /// <summary>
        /// Size of the string table
        /// </summary>
        public uint Size => (uint)_index.Count;

        /// <summary>
        /// Returns all strings by indexed order
        /// </summary>
        public IEnumerable<string> OrderedStrings => _index
            .OrderBy(kv => kv.Value)
            .Select(kv => kv.Key)
        ;
    }
}
