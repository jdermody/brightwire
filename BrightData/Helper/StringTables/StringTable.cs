using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using BrightData.Buffer;
using BrightData.Types;
using CommunityToolkit.HighPerformance.Buffers;

namespace BrightData.Helper.StringTables
{
    /// <summary>
    /// File based string table that has been created with InMemoryStringTableBuilder
    /// </summary>
    public class StringTable(ReadOnlyMemory<OffsetAndSize> stringTable, ReadOnlyMemory<byte> stringData) : IStringTableInMemory, IHaveMemory<byte>
    {
        /// <summary>
        /// Creates a string table from bytes
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public static StringTable Create(ReadOnlyMemory<byte> data)
        {
            var (Item1, Item2) = data.GetTupleFromBlockHeader<OffsetAndSize, byte>();
            return new StringTable(
                Item1,
                Item2
            );
        }

        /// <summary>
        /// Creates a string table from a file
        /// </summary>
        /// <param name="filePath"></param>
        /// <returns></returns>
        public static async Task<StringTable> Create(string filePath)
        {
            return Create(await File.ReadAllBytesAsync(filePath));
        }

        /// <inheritdoc />
        public ReadOnlyMemory<byte> ReadOnlyMemory => BlockHeader.Combine(ReadOnlyMultiTypeSpanTuple.Create(
            stringTable.Span,
            stringData.Span
        ));

        /// <inheritdoc />
        public string GetString(uint stringIndex) => Encoding.UTF8.GetString(GetUtf8(stringIndex));

        /// <inheritdoc />
        public ReadOnlySpan<byte> GetUtf8(uint stringIndex) => stringTable.Span[(int)stringIndex].GetSpan(stringData.Span);

        /// <inheritdoc />
        public string[] GetAll(int maxStringSize = 1024)
        {
            var span = stringTable.Span;
            var dataSpan = stringData.Span;

            var ret = new string[Size];
            for (var i = 0U; i < Size; i++)
                ret[i] = Encoding.UTF8.GetString(span[(int)i].GetSpan(dataSpan).TruncateUtf8(maxStringSize));
            return ret;
        }

        /// <inheritdoc />
        public uint Size => (uint)stringTable.Length;

        /// <summary>
        /// Creates a string indexer
        /// </summary>
        /// <param name="type">Type of string indexer to create</param>
        /// <param name="maxStringSize">Expected maximum string size - the decode buffers are grown automatically if the table contains larger strings</param>
        /// <returns></returns>
        /// <exception cref="NotImplementedException"></exception>
        public IIndexStrings GetStringIndexer(StringIndexType type = StringIndexType.Dictionary, int maxStringSize = 1024)
        {
            var span = stringTable.Span;
            var dataSpan = stringData.Span;
            IIndexStrings ret;
            switch (type) {
                case StringIndexType.Dictionary: {
                    ret = new FrozenDictionaryStringIndexer(span, dataSpan, maxStringSize);
                    break;
                }
                case StringIndexType.Trie: {
                    using var buffer = SpanOwner<char>.Allocate(GetDecodeBufferSize(maxStringSize));
                    var bufferSpan = buffer.Span;
                    var trieBuilder = new UniqueIndexedStringTrie<char>.Builder();
                    for (var i = 0U; i < Size; i++) {
                        var utf8 = span[(int)i].GetSpan(dataSpan);
                        var bufferSize = Encoding.UTF8.GetChars(utf8, bufferSpan);
                        trieBuilder.Add(bufferSpan[..bufferSize], i);
                    }
                    ret = new TrieStringIndexer(trieBuilder.Build(), this);
                    break;
                }
                default:
                    throw new NotImplementedException(type.ToString());
            }

            return ret;
        }

        /// <summary>
        /// Creates a string indexer from a tokenizer (characters are mapped to a series of integers, for example from Byte Pair Encoding)
        /// </summary>
        /// <param name="tokenizer"></param>
        /// <param name="maxStringSize">Expected maximum string size - the decode buffer is grown automatically if the table contains larger strings</param>
        /// <returns></returns>
        public IIndexStrings GetStringIndexer(Func<ReadOnlySpan<char>, ReadOnlySpan<int>> tokenizer, int maxStringSize = 1024)
        {
            // build the tokenized trie
            using var buffer = SpanOwner<char>.Allocate(GetDecodeBufferSize(maxStringSize));
            var bufferSpan = buffer.Span;
            var span = stringTable.Span;
            var dataSpan = stringData.Span;
            var trieBuilder = new UniqueIndexedStringTrie<int>.Builder();
            for (var i = 0U; i < Size; i++) {
                var utf8 = span[(int)i].GetSpan(dataSpan);
                var bufferSize = Encoding.UTF8.GetChars(utf8, bufferSpan);
                trieBuilder.Add(tokenizer(bufferSpan[..bufferSize]), i);
            }

            return new TokenizedTrieStringIndexer(trieBuilder.Build(), this, tokenizer);
        }

        /// <summary>
        /// Returns a buffer size that is guaranteed to hold the decode of the largest string in the table - 
        /// a utf-8 string never decodes to more characters than it has bytes
        /// </summary>
        /// <param name="maxStringSize">Expected maximum string size</param>
        int GetDecodeBufferSize(int maxStringSize)
        {
            var span = stringTable.Span;
            var size = maxStringSize;
            for (var i = 0; i < span.Length; i++)
                if (span[i].Size > (uint)size)
                    size = (int)span[i].Size;
            return size;
        }
    }
}
