using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using BrightData.Buffer;
using CommunityToolkit.HighPerformance.Buffers;

namespace BrightData.Helper.StringTables
{
    internal class FrozenDictionaryStringIndexer : IIndexStrings
    {
        readonly FrozenDictionary<string, uint> _data;

        public FrozenDictionaryStringIndexer(ReadOnlySpan<OffsetAndSize> stringPointers, ReadOnlySpan<byte> utf8Data, int maxStringSize)
        {
            // the decode buffer must fit the largest string in the table - a utf-8 string never decodes to 
            // more characters than it has bytes, so the byte length is a safe upper bound
            var bufferSize = maxStringSize;
            foreach (ref readonly var str in stringPointers)
                if (str.Size > (uint)bufferSize)
                    bufferSize = (int)str.Size;

            using var buffer = SpanOwner<char>.Allocate(bufferSize);
            var stringBuffer = buffer.Span;
            var data = new KeyValuePair<string, uint>[stringPointers.Length];
            var index = 0U;
            foreach (ref readonly var str in stringPointers) {
                var utf8 = str.GetSpan(utf8Data);
                var charCount = Encoding.UTF8.GetChars(utf8, stringBuffer);
                data[index] = new(new(stringBuffer[..charCount]), index);
                ++index;
            }
            _data = data.ToFrozenDictionary();
        }

        public uint Size => (uint)_data.Count;

        [SkipLocalsInit]
        public uint GetIndex(ReadOnlySpan<char> str)
        {
            Span<char> temp = stackalloc char[str.Length];
            var size = str.Trim().ToLowerInvariant(temp);

            var lookup = _data.GetAlternateLookup<ReadOnlySpan<char>>();
            if (size >= 0 && lookup.TryGetValue(temp[..size], out var ret))
                return ret;

            if (size < 0) {
                // lowercasing expanded past the stack buffer (rare special casing) - fall back to the heap
                var heap = str.Trim().ToString().ToLowerInvariant();
                if (lookup.TryGetValue(heap, out var heapRet))
                    return heapRet;
            }
            return uint.MaxValue;
        }

        public IEnumerable<string> OrderedStrings => _data
            .OrderBy(static kv => kv.Value)
            .Select(static kv => kv.Key)
        ;
    }
}
