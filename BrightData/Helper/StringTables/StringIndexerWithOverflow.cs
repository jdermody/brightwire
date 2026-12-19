using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace BrightData.Helper.StringTables
{
    /// <summary>
    /// A string indexer that provides an overflow buffer to index strings that are not represented in an underlying string indexer
    /// </summary>
    /// <remarks>
    /// Strings that the underlying indexer does not contain are added to an overflow dictionary and indexed after the 
    /// underlying indexer's strings - the underlying indexer must therefore have a fixed size (such as a frozen dictionary 
    /// indexer created from a string table)
    /// </remarks>
    /// <param name="indexer">Underlying string indexer</param>
    public class StringIndexerWithOverflow(IIndexStrings indexer) : IIndexStrings
    {
        readonly DictionaryStringIndexer _overflow = new();

        /// <inheritdoc />
        public uint Size => indexer.Size + _overflow.Size;

        /// <inheritdoc />
        [SkipLocalsInit]
        public uint GetIndex(ReadOnlySpan<char> str)
        {
            Span<char> temp = stackalloc char[str.Length];
            var size = str.Trim().ToLowerInvariant(temp);

            if (size >= 0)
                return ResolveIndex(temp[..size]);

            // lowercasing expanded past the stack buffer (rare special casing) - fall back to the heap
            var heap = str.Trim().ToString().ToLowerInvariant();
            return ResolveIndex(heap);
        }

        uint ResolveIndex(ReadOnlySpan<char> normalized)
        {
            var ret = indexer.GetIndex(normalized);
            return ret != uint.MaxValue 
                ? ret 
                // offset past the underlying indexer's range so that overflow indices do not collide with its indices
                : indexer.Size + _overflow.GetIndex(normalized)
            ;
        }

        /// <inheritdoc />
        public IEnumerable<string> OrderedStrings
        {
            get
            {
                foreach(var item in indexer.OrderedStrings)
                    yield return item;

                foreach (var item in _overflow.OrderedStrings)
                    yield return item;
            }
        }

        /// <summary>
        /// Additional strings that have been indexed
        /// </summary>
        public uint AdditionalStringCount => _overflow.Size;

        /// <summary>
        /// Additional strings that were not in the underlying string indexer
        /// </summary>
        public IEnumerable<string> AdditionalStrings => _overflow.OrderedStrings;
    }
}
