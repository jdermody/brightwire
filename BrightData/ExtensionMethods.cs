using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using BrightData.Buffer.Operations;
using BrightData.Converter;
using BrightData.DataTable;
using BrightData.Helper;
using BrightData.Helper.Vectors;
using BrightData.LinearAlgebra.Clustering;
using BrightData.LinearAlgebra.ReadOnly;
using CommunityToolkit.HighPerformance;
using CommunityToolkit.HighPerformance.Buffers;
using BrightData.Types;

namespace BrightData
{
    public static partial class ExtensionMethods
    {
        /// <summary>
        /// Converts a type code to a type
        /// </summary>
        /// <param name="code">Type code</param>
        /// <returns></returns>
        public static Type ToType(this TypeCode code)
        {
            return code switch
            {
                TypeCode.Boolean  => typeof(bool),
                TypeCode.Byte     => typeof(byte),
                TypeCode.Char     => typeof(char),
                TypeCode.DateTime => typeof(DateTime),
                TypeCode.Decimal  => typeof(decimal),
                TypeCode.Double   => typeof(double),
                TypeCode.Int16    => typeof(short),
                TypeCode.Int32    => typeof(int),
                TypeCode.Int64    => typeof(long),
                TypeCode.Object   => typeof(object),
                TypeCode.SByte    => typeof(sbyte),
                TypeCode.Single   => typeof(float),
                TypeCode.String   => typeof(string),
                TypeCode.UInt16   => typeof(ushort),
                TypeCode.UInt32   => typeof(uint),
                TypeCode.UInt64   => typeof(ulong),
                _                 => throw new ArgumentOutOfRangeException(nameof(code))
            };
        }

        /// <summary>
        /// Sets a value only if the value is not null
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="metadata"></param>
        /// <param name="name"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public static bool SetIfNotNull<T>(this MetaData metadata, string name, T? value)
            where T : struct, IConvertible
        {
            if (value.HasValue) {
                metadata.Set(name, value.Value);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Sets a value only if the value is not null
        /// </summary>
        /// <param name="metadata"></param>
        /// <param name="name"></param>
        /// <param name="value"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public static bool SetIfNotNull<T>(this MetaData metadata, string name, T? value)
            where T : class, IConvertible
        {
            if (value != null) {
                metadata.Set(name, value);
                return true;
            }
            return false;
        }

        static readonly ConcurrentDictionary<(Type From, Type To), bool> ConversionCache = new();

        /// <summary>
        /// Checks if one type can be cast to another
        /// </summary>
        /// <param name="from"></param>
        /// <param name="to"></param>
        /// <returns></returns>
        public static bool HasConversionOperator(this Type from, Type to)
        {
            ArgumentNullException.ThrowIfNull(from);
            ArgumentNullException.ThrowIfNull(to);
            return ConversionCache.GetOrAdd((from, to), static key => {
                try {
                    // If this succeeds then we can cast 'from' type to 'to' type using implicit coercion
                    var inp = Expression.Parameter(key.From, "inp");
                    Expression.Lambda(Expression.Convert(inp, key.To), inp).Compile();
                    return true;
                }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException) {
                    return false;
                }
            });
        }

        /// <summary>
        /// Randomly shuffles the items in the sequence
        /// </summary>
        /// <param name="seq"></param>
        /// <param name="rnd">Random number generator to use</param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public static T[] Shuffle<T>(this IEnumerable<T> seq, ThreadSafeRandom rnd)
        {
            //return seq.OrderBy(_ => rnd.Next());
            var arr = seq.ToArray();
            for (var i = arr.Length - 1; i > 0; i--) {
                var j = rnd.Next(0, i + 1);
                (arr[i], arr[j]) = (arr[j], arr[i]);
            }
            return arr;
        }

        /// <summary>
        /// Splits the sequence into two arrays (either "training" or "test")
        /// </summary>
        /// <param name="seq"></param>
        /// <param name="trainPercentage">Percentage of items to add to the training array</param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public static (T[] Training, T[] Test) Split<T>(this T[] seq, double trainPercentage = 0.8)
        {
            ArgumentNullException.ThrowIfNull(seq);
            if (!double.IsFinite(trainPercentage) || trainPercentage is < 0 or > 1)
                throw new ArgumentOutOfRangeException(nameof(trainPercentage), trainPercentage, "Train percentage must be between 0 and 1 inclusive.");
            var trainingCount = Math.Clamp(System.Convert.ToInt32(seq.Length * trainPercentage), 0, seq.Length);
            // Segment copies instead of an int[Length] index list plus LINQ Take/Skip iterators:
            // identical order-preserving semantics, O(n) with no intermediate allocations.
            var training = new T[trainingCount];
            Array.Copy(seq, 0, training, 0, trainingCount);
            var test = new T[seq.Length - trainingCount];
            Array.Copy(seq, trainingCount, test, 0, test.Length);
            return (training, test);
        }

        /// <summary>
        /// Sample with replacement
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="list"></param>
        /// <param name="count">Number of samples</param>
        /// <param name="rnd">Random number generator to use</param>
        /// <returns></returns>
        public static T[] Bag<T>(this T[] list, uint count, ThreadSafeRandom rnd)
        {
            ArgumentNullException.ThrowIfNull(list);
            ArgumentNullException.ThrowIfNull(rnd);
            if (count == 0)
                return [];
            if (list.Length == 0)
                throw new ArgumentException("Cannot sample from an empty list.", nameof(list));
            return [
                ..count.AsRange()
                .Select(_ => list[rnd.Next(0, list.Length)])
            ];
        }

        /// <summary>
        /// Item name
        /// </summary>
        /// <param name="metadata"></param>
        /// <param name="defaultName">Name to use if no name was set</param>
        /// <returns></returns>
        public static string GetName(this MetaData metadata, string defaultName = "") => metadata.Get(Consts.Name, defaultName);

        /// <summary>
        /// Item index
        /// </summary>
        /// <param name="metadata"></param>
        /// <returns></returns>
        public static uint GetColumnIndex(this MetaData metadata) => metadata.Get(Consts.ColumnIndex, uint.MaxValue);

        /// <summary>
        /// True if the item is numeric
        /// </summary>
        /// <param name="metadata"></param>
        /// <returns></returns>
        public static bool IsNumeric(this MetaData metadata) => metadata.Get(Consts.IsNumeric, false);

        /// <summary>
        /// True if the item is a target
        /// </summary>
        /// <param name="metadata"></param>
        /// <returns></returns>
        public static bool IsTarget(this MetaData metadata) => metadata.Get(Consts.IsTarget, false);

        /// <summary>
        /// True if the item is categorical
        /// </summary>
        /// <param name="metadata"></param>
        /// <returns></returns>
        public static bool IsCategorical(this MetaData metadata) => metadata.Get(Consts.IsCategorical, false);

        /// <summary>
        /// True if the item is sequential
        /// </summary>
        /// <param name="metadata"></param>
        /// <returns></returns>
        public static bool IsSequential(this MetaData metadata) => metadata.Get(Consts.IsSequential, false);

        /// <summary>
        /// Writes available meta data to a new meta data store
        /// </summary>
        /// <param name="writer"></param>
        /// <returns></returns>
        public static MetaData GetMetaData(this IWriteToMetaData writer)
        {
            var ret = new MetaData();
            writer.WriteTo(ret);
            return ret;
        }

        /// <summary>
        /// Lazy create a float converter per context
        /// </summary>
        /// <param name="context"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public static ICanConvert<T, float> GetFloatConverter<T>(this BrightDataContext context) where T: struct
        {
            return context.Get($"float-converter({typeof(T)})", () => new ConvertToFloat<T>());
        }

        /// <summary>
        /// Generates a range of positive integers
        /// </summary>
        /// <param name="count">Upper bound</param>
        /// <returns></returns>
        public static IEnumerable<uint> AsRange(this uint count)
        {
            if (count > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(count), count, "Count must not exceed int.MaxValue.");
            return Enumerable.Range(0, (int)count).Select(i => (uint)i);
        }

        /// <summary>
        /// Generates a range of positive integers
        /// </summary>
        /// <param name="count">Upper bound</param>
        /// <returns></returns>
        public static IEnumerable<uint> AsRange(this int count)
        {
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count), count, "Count must not be negative.");
            return Enumerable.Range(0, count).Select(i => (uint)i);
        }

        /// <summary>
        /// Generates a range of positive integers
        /// </summary>
        /// <param name="range"></param>
        /// <returns></returns>
        public static IEnumerable<uint> AsRange(this Range range)
        {
            if (range.Start.IsFromEnd || range.End.IsFromEnd)
                throw new ArgumentException("Range must be bounded from the start (not open-ended or from the end).", nameof(range));
            if (range.Start.Value < 0 || range.End.Value < range.Start.Value)
                throw new ArgumentOutOfRangeException(nameof(range), range, "Range must have a non-negative start and an end greater than or equal to the start.");
            return Enumerable.Range(range.Start.Value, range.End.Value - range.Start.Value).Select(i => (uint)i);
        }

        /// <summary>
        /// Generates a range of positive integers
        /// </summary>
        /// <param name="count"></param>
        /// <param name="start"></param>
        /// <returns></returns>
        public static IEnumerable<uint> AsRange(this uint count, uint start)
        {
            // ulong arithmetic: the end point (start + count - 1) must fit within int.MaxValue
            // (and the count itself must be expressible as an int for Enumerable.Range).
            if (count > int.MaxValue || start > int.MaxValue || (ulong)start + count > (ulong)int.MaxValue + 1)
                throw new ArgumentOutOfRangeException(nameof(count), count, "Range must fit within int.MaxValue.");
            return Enumerable.Range((int)start, (int)count).Select(i => (uint)i);
        }

        /// <summary>
        /// Generates a range of positive integers
        /// </summary>
        /// <param name="count"></param>
        /// <param name="start"></param>
        /// <returns></returns>
        public static IEnumerable<uint> AsRange(this int count, int start)
        {
            // Long arithmetic: 'int.MaxValue - start + 1' overflows to int.MinValue when start is 0,
            // which would wrongly reject every valid count.
            if (count < 0 || start < 0 || (long)start + count > (long)int.MaxValue + 1)
                throw new ArgumentOutOfRangeException(nameof(count), count, "Range must have non-negative count and start and fit within int.MaxValue.");
            return Enumerable.Range(start, count).Select(i => (uint)i);
        }

        /// <summary>
        /// Aggregates a list of floats
        /// </summary>
        /// <param name="operation"></param>
        /// <param name="data">Data to aggregate</param>
        /// <returns></returns>
        public static float Aggregate(this AggregationType operation, IEnumerable<float> data)
        {
            return operation switch {
                AggregationType.Sum => data.Sum(),
                AggregationType.Average => data.Average(),
                AggregationType.Max => data.Max(),
                AggregationType.Min => data.Min(),
                // All defined AggregationType values are handled above; this arm is reachable only for
                // an invalid cast (e.g. (AggregationType)99) and reports the offending value.
                _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, $"Unsupported aggregation type: {operation}")
            };
        }

        /// <summary>
        /// Sets this as a target
        /// </summary>
        /// <param name="metaData"></param>
        /// <param name="isTarget"></param>
        /// <returns></returns>
        public static MetaData SetTarget(this MetaData metaData, bool isTarget)
        {
            metaData.Set(Consts.IsTarget, isTarget);
            return metaData;
        }

        /// <summary>
        /// Sets this as categorical
        /// </summary>
        /// <param name="metaData"></param>
        /// <param name="isCategorical"></param>
        /// <returns></returns>
        public static MetaData SetIsCategorical(this MetaData metaData, bool isCategorical)
        {
            metaData.Set(Consts.IsCategorical, isCategorical);
            return metaData;
        }

        /// <summary>
        /// Sets this as one hot encoded
        /// </summary>
        /// <param name="metaData"></param>
        /// <param name="isOneHotEncoded"></param>
        /// <returns></returns>
        public static MetaData SetIsOneHot(this MetaData metaData, bool isOneHotEncoded)
        {
            metaData.Set(Consts.IsOneHot, isOneHotEncoded);
            return metaData;
        }

        /// <summary>
        /// Sets the name
        /// </summary>
        /// <param name="metaData"></param>
        /// <param name="name">Name</param>
        public static MetaData SetName(this MetaData metaData, string name)
        {
            metaData.Set(Consts.Name, name);
            return metaData;
        }

        /// <summary>
        /// Returns the file path associated with the metadata (if any)
        /// </summary>
        /// <param name="metaData"></param>
        /// <returns>File path</returns>
        public static string GetFilePath(this MetaData metaData) => metaData.Get(Consts.FilePath, "");

        /// <summary>
        /// Groups items and counts each group
        /// </summary>
        /// <param name="items"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public static IEnumerable<(T Item, uint Count)> GroupAndCount<T>(this IEnumerable<T> items) => items
            .GroupBy(d => d)
            .Select(g => (g.Key, (uint)g.Count()))
        ;

        /// <summary>
        /// Formats groups of items
        /// </summary>
        /// <param name="items"></param>
        /// <param name="separator">Group separator</param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public static string Format<T>(this IEnumerable<(T Item, uint Count)> items, char separator = ';') =>
            String.Join(separator, items.Select(i => $"{i.Item}: {i.Count}"));

        /// <summary>
        /// Enables or disables legacy (version 2) binary serialization - only when reading
        /// </summary>
        /// <param name="context"></param>
        /// <param name="use">True to enable</param>
        public static void UseLegacySerializationInput(this BrightDataContext context, bool use = true) => context.Set(Consts.LegacyFloatSerialisationInput, use);

        /// <summary>
        /// Creates a data encoder
        /// </summary>
        /// <param name="context"></param>
        /// <returns></returns>
        public static DataEncoder GetDataEncoder(this BrightDataContext context) => new(context);

        /// <summary>
        /// Converts the object to a serialized buffer
        /// </summary>
        /// <param name="writable"></param>
        /// <returns></returns>
        public static byte[] GetData(this ICanWriteToBinaryWriter writable)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writable.WriteTo(writer);
            writer.Flush();
            return stream.ToArray();
        }

        /// <summary>
        /// Writes the enumerable to a comma separated string
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="items">Items to write</param>
        public static string AsCommaSeparated<T>(this IEnumerable<T> items)
        {
            var sb = new StringBuilder();
            sb.Append('[');
            var isFirst = true;
            foreach (var item in items) {
                if (isFirst)
                    isFirst = false;
                else
                    sb.Append(", ");
                sb.Append(item);
            }
            sb.Append(']');
            return sb.ToString();
        }

        /// <summary>
        /// Reads an array of T from the stream
        /// </summary>
        /// <param name="stream">Stream to read from</param>
        /// <param name="size">Number of items to read</param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        /// <exception cref="Exception"></exception>
        public static T[] ReadArray<T>(this Stream stream, uint size) where T: struct
        {
            ArgumentNullException.ThrowIfNull(stream);
            var ret = new T[size];
            try {
                stream.ReadExactly(MemoryMarshal.AsBytes(ret.AsSpan()));
            }
            catch (EndOfStreamException ex) {
                throw new ArgumentException("Unexpected end of file", nameof(stream), ex);
            }
            return ret;
        }

        /// <summary>
        /// Reads an array of T from the stream
        /// </summary>
        /// <param name="stream">Stream to read from</param>
        /// <param name="size">Number of items to read</param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        /// <exception cref="Exception"></exception>
        public static T[] ReadArray<T>(this Stream stream, int size) where T: struct
        {
            if (size < 0)
                throw new ArgumentOutOfRangeException(nameof(size), size, "Size must not be negative.");
            return ReadArray<T>(stream, (uint)size);
        }

        /// <summary>
        /// Combines each contiguous block of items with each item that follows it: for every start
        /// position and block length, the block is yielded with each subsequent item appended. For
        /// example [1, 2, 3] yields [1, 2], [1, 3], [1, 2, 3] and [2, 3]; a single-element array
        /// yields that element, and the full array is among the results for longer arrays.
        /// </summary>
        /// <remarks>
        /// The result count is (n+1)n(n-1)/6 for an n-element array (n >= 2) - cubic growth: 10
        /// results for a 4-element array, 364 for 13, ~166 million for 1000. Pass
        /// <paramref name="maxResults"/> to cap enumeration for large inputs.
        /// </remarks>
        /// <typeparam name="T"></typeparam>
        /// <param name="items">Array to combine blocks from</param>
        /// <param name="maxResults">Optional upper bound on the number of results yielded; enumeration stops once the bound is reached. Null for no limit; must not be negative.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxResults"/> is negative (on first enumeration, as this is an iterator method)</exception>
        public static IEnumerable<ImmutableList<T>> FindPermutations<T>(this T[] items, int? maxResults = null)
        {
            ArgumentNullException.ThrowIfNull(items);
            if (maxResults is < 0)
                throw new ArgumentOutOfRangeException(nameof(maxResults), maxResults, "Max results must not be negative.");
            var max = maxResults ?? int.MaxValue;
            var count = 0;

            if (items.Length == 1) {
                if (count < max)
                    yield return ImmutableList<T>.Empty.Add(items[0]);
            } else {
                // For each contiguous block [pos, pos+size), append each item that follows the block
                for (var pos = 0; pos < items.Length - 1; pos++) {
                    for (var size = 1; size < items.Length; size++) {
                        var prefixIndices = size.AsRange(pos).Where(i => i < items.Length);
                        var prefix = new Lazy<ImmutableList<T>>(() => [.. prefixIndices.Select(i => items[i])]);
                        for (var i = pos + size; i < items.Length; i++) {
                            if (count >= max)
                                yield break;
                            yield return prefix.Value.Add(items[i]);
                            ++count;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Enumerates all unique pairs of items within the array
        /// [1, 2, 3] => [1,2], [1,3], [2,3]
        /// </summary>
        /// <param name="items"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public static IEnumerable<(T First, T Second)> FindAllPairs<T>(this T[] items)
        {
            for (int i = 0, len = items.Length; i < len; i++) {
                for (var j = i + 1; j < len; j++)
                    yield return (items[i], items[j]);
            }
        }

        /// <summary>
        /// Enumerates a stream as a series of structs. This is best for small structs such as int32 etc. as the values are not passed by reference.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="stream"></param>
        /// <param name="count">Total count to return</param>
        /// <param name="tempBufferSize">Size of temp buffer to use</param>
        /// <returns></returns>
        public static IEnumerable<T> Enumerate<T>(this Stream stream, uint count, int tempBufferSize = 8192)
            where T : unmanaged
        {
            if (count < tempBufferSize) {
                // simple case
                var buffer = stream.ReadArray<T>(count);
                for(uint i = 0; i < count; i++)
                    yield return buffer[i];
            }
            else {
                // buffered read
                var temp = ArrayPool<T>.Shared.Rent(tempBufferSize);
                try {
                    var totalRead = 0;
                    while (totalRead < count) {
                        var remaining = count - totalRead;
                        var actualBufferSize = Math.Min(temp.Length, remaining > int.MaxValue ? int.MaxValue : (int)remaining);
                        var ptr = temp.AsSpan()[..actualBufferSize];
                        stream.ReadExactly(MemoryMarshal.AsBytes(ptr));
                        for (var i = 0; i < actualBufferSize; i++)
                            yield return temp[i];
                        totalRead += actualBufferSize;
                    }
                }
                finally {
                    ArrayPool<T>.Shared.Return(temp);
                }
            }
        }

        /// <summary>
        /// Writes unmanaged items to a stream as a byte array
        /// </summary>
        /// <param name="items">Unmanaged items to write</param>
        /// <param name="stream">Destination stream</param>
        /// <param name="tempBufferSize">Size of buffer</param>
        /// <typeparam name="T"></typeparam>
        public static void WriteTo<T>(this IEnumerable<T> items, Stream stream, int tempBufferSize = 8192) where T: unmanaged
        {
            using var buffer = SpanOwner<T>.Allocate(tempBufferSize);
            var span = buffer.Span;
            var index = 0;

            foreach (var item in items) {
                span[index++] = item;
                if (index == buffer.Length) {
                    stream.Write(span.AsBytes());
                    index = 0;
                }
            }
            if(index > 0)
                stream.Write(span[..index].AsBytes());
        }

        /// <summary>
        /// Finds the unique ranges of indices within a sequence
        /// </summary>
        /// <param name="indices"></param>
        /// <returns></returns>
        public static IEnumerable<(uint First, uint Last)> FindDistinctContiguousRanges(this IEnumerable<uint> indices)
        {
            uint? prev = null, startRange = null, nextInRange = null;

            foreach (var item in indices.OrderBy(d => d)) {
                if(prev == item)
                    continue;

                if (item == nextInRange) {
                    prev = item;
                    nextInRange = item + 1;
                    continue;
                }

                if (startRange.HasValue)
                    yield return (startRange.Value, prev!.Value);

                startRange = item;
                nextInRange = item + 1;
                prev = item;
            }
            if (startRange.HasValue)
                yield return (startRange.Value, prev!.Value);
        }

        /// <summary>
        /// Creates a new table builder
        /// </summary>
        /// <param name="context"></param>
        /// <returns></returns>
        public static IBuildDataTables CreateTableBuilder(this BrightDataContext context) => new ColumnOrientedDataTableBuilder(context);

        /// <summary>
        /// Creates a new table builder
        /// </summary>
        /// <param name="context"></param>
        /// <param name="maxDistinctItems">Default maximum distinct items to track per column (enables string pool deduplication), null to disable by default</param>
        /// <returns></returns>
        public static IBuildDataTables CreateTableBuilder(this BrightDataContext context, uint? maxDistinctItems) =>
            new ColumnOrientedDataTableBuilder(context, maxDistinctItems: maxDistinctItems);

        /// <summary>
        /// Disposes a collection of disposables
        /// </summary>
        /// <param name="disposables"></param>
        public static void DisposeAll(this IEnumerable<IDisposable> disposables)
        {
            foreach(var item in disposables)
                item.Dispose();
        }

        /// <summary>
        /// Converts a single object into an enumerator that will enumerate that object once
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="obj">Item to enumerate (once)</param>
        /// <returns></returns>
        public static IEnumerable<T> ToEnumerable<T>(this T obj)
        {
            yield return obj;
        }

        /// <summary>
        /// Extracts an array of floats
        /// </summary>
        /// <param name="spanOwner"></param>
        /// <returns></returns>
        public static T[] ToArray<T>(this IHaveSpanOf<T> spanOwner)
        {
            var temp = SpanOwner<T>.Empty;
            var span = spanOwner.GetSpan(ref temp, out var wasTempUsed);
            try {
                return span.ToArray();
            }
            finally {
                if(wasTempUsed)
                    temp.Dispose();
            }
        }

        /// <summary>
        /// Copies tensor values to another tensor
        /// </summary>
        /// <param name="source">Copy from</param>
        /// <param name="target">Copy to</param>
        public static void CopyTo(this IHaveReadOnlyTensorSegment<float> source, IHaveTensorSegment<float> target)
        {
            source.ReadOnlySegment.CopyTo(target.Segment);
        }

        /// <summary>
        /// Attempts to parse a string into a date
        /// </summary>
        /// <param name="str">String that contains a valid date</param>
        /// <returns></returns>
        /// <exception cref="Exception"></exception>
        public static DateTime ToDateTime(this string str)
        {
            if (DateTime.TryParse(str, out var ret))
                return ret;

            var formatInfo = new DateTimeFormatInfo();
            var styles = DateTimeStyles.AllowWhiteSpaces;
            if (DateTime.TryParse(str, formatInfo, styles, out ret))
                return ret;

            // 20150225T000000
            if (DateTime.TryParseExact(str, "yyyyMMddTHHmmss", formatInfo, styles, out ret))
                return ret;

            // 20070405143000
            if (DateTime.TryParseExact(str, "yyyyMMddHHmmss", formatInfo, styles, out ret))
                return ret;

            // 200704051430
            if (DateTime.TryParseExact(str, "yyyyMMddHHmm", formatInfo, styles, out ret))
                return ret;

            // 19950204
            if (DateTime.TryParseExact(str, "yyyyMMdd", formatInfo, styles, out ret))
                return ret;

            throw new FormatException($"{str} was not recognised as a valid date");
        }

        /// <summary>
        /// Re references each item in the memory as an object
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="block"></param>
        /// <returns></returns>
        public static ReadOnlyMemory<object> AsObjects<T>(this ReadOnlyMemory<T> block) where T: notnull
        {
            var index = 0;
            var ret = new object[block.Length];
            foreach (ref readonly var item in block.Span)
                ret[index++] = item;
            return ret;
        }

        static (Type, uint) GetTypeAndSize<T>() => (typeof(T), (uint)Unsafe.SizeOf<T>());

        /// <summary>
        /// Executes multiple operations as one
        /// </summary>
        /// <param name="operations"></param>
        /// <param name="notify"></param>
        /// <param name="msg"></param>
        /// <param name="ct"></param>
        /// <returns></returns>
        public static Task ExecuteAllAsOne(this IOperation[] operations, INotifyOperationProgress? notify = null, string? msg = null, CancellationToken ct = default)
        {
            if (operations.Length == 1)
                return operations[0].Execute(notify, msg, ct);
            if (operations.Length > 1)
                return new AggregateOperation(operations).Execute(notify, msg, ct);
            return Task.CompletedTask;
        }

        /// <summary>
        /// Writes the async enumerable to a memory block
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="enumerable"></param>
        /// <returns></returns>
        public static async Task<ReadOnlyMemory<T>> ToMemory<T>(this IAsyncEnumerable<T> enumerable)
        {
            using var buffer = new ArrayPoolBufferWriter<T>();
            await foreach (var item in enumerable) {
                buffer.GetSpan(1)[0] = item;
                buffer.Advance(1);
            }
            // Copy before disposal: WrittenMemory is backed by pooled arrays that
            // are returned to the pool when the writer is disposed.
            return new Memory<T>(buffer.WrittenSpan.ToArray());
        }

        /// <summary>
        /// Writes items from an async enumerable to an array
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="enumerable"></param>
        /// <param name="size"></param>
        /// <returns></returns>
        public static async Task<T[]> ToArrayAsync<T>(this IAsyncEnumerable<T> enumerable, uint size)
        {
            var ret = new T[size];
            var index = 0;
            await foreach (var item in enumerable) {
                if (index >= ret.Length)
                    break;
                ret[index++] = item;
            }
            // Take semantics: when the enumerable yields fewer items than requested, return just
            // the items produced rather than a full-length array padded with default values.
            return index == ret.Length ? ret : ret[..index];
        }


        /// <summary>
        /// Returns the first item from the enumerator (or null if no item is available)
        /// </summary>
        /// <param name="items"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public static async Task<T?> FirstOrDefault<T>(this IAsyncEnumerable<T> items)
        {
            await using var enumerator = items.GetAsyncEnumerator();
            if (await enumerator.MoveNextAsync()) {
                return enumerator.Current;
            }

            return default;
        }

        /// <summary>
        /// Returns the first item from the enumerator
        /// </summary>
        /// <param name="items"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public static async Task<T> First<T>(this IAsyncEnumerable<T> items)
        {
            await using var enumerator = items.GetAsyncEnumerator();
            if (await enumerator.MoveNextAsync())
                return enumerator.Current;
            throw new ArgumentException("Enumerator contained no elements");
        }

        /// <summary>
        /// Converts an async enumerable of multidimensional arrays to a list of float arrays
        /// </summary>
        /// <param name="vectorData"></param>
        /// <returns></returns>
        public static async Task<List<float[]>> ToFloatVectors(this IAsyncEnumerable<float[,]> vectorData)
        {
            var ret = new List<float[]>();
            await foreach (var vector in vectorData)
                AddRows(vector, ret);
            return ret;

            static void AddRows(Span2D<float> data, List<float[]> output)
            {
                for(var i = 0; i < data.Height; i++)
                    output.Add(data.GetRowSpan(i).ToArray());
            }
        }

        /// <summary>
        /// Converts an async enumerable of multidimensional arrays to a buffer of vectors
        /// </summary>
        /// <param name="vectorData"></param>
        /// <returns></returns>
        public static async Task<IReadOnlyBufferWithMetaData<ReadOnlyVector<float>>> ToVectors(this IAsyncEnumerable<float[,]> vectorData)
        {
            var ret = (ICompositeBuffer<ReadOnlyVector<float>>)BrightDataType.Vector.CreateCompositeBuffer();
            await foreach (var vector in vectorData)
                AddRows(vector, ret);
            return ret;

            static void AddRows(Span2D<float> data, ICompositeBuffer<ReadOnlyVector<float>> output)
            {
                for(var i = 0; i < data.Height; i++)
                    output.Append(new ReadOnlyVector<float>(data.GetRowSpan(i).ToArray()));
            }
        }

        /// <summary>
        /// Converts an async enumerable of multidimensional arrays to a buffer of index lists
        /// </summary>
        /// <param name="vectorData"></param>
        /// <returns></returns>
        public static async Task<IReadOnlyBufferWithMetaData<IndexList>> ToIndexLists(this IAsyncEnumerable<float[,]> vectorData)
        {
            var ret = (ICompositeBuffer<IndexList>)BrightDataType.IndexList.CreateCompositeBuffer();
            await foreach (var vector in vectorData)
                AddRows(vector, ret);
            return ret;

            static void AddRows(Span2D<float> data, ICompositeBuffer<IndexList> output)
            {
                for(var i = 0; i < data.Height; i++)
                    output.Append(new IndexList(data.GetRowSpan(i)));
            }
        }

        /// <summary>
        /// Converts an async enumerable of multidimensional arrays to a buffer of weighted index lists
        /// </summary>
        /// <param name="vectorData"></param>
        /// <returns></returns>
        public static async Task<IReadOnlyBufferWithMetaData<WeightedIndexList>> ToWeightedIndexLists(this IAsyncEnumerable<float[,]> vectorData)
        {
            var ret = (ICompositeBuffer<WeightedIndexList>)BrightDataType.IndexList.CreateCompositeBuffer();
            await foreach (var vector in vectorData)
                AddRows(vector, ret);
            return ret;

            static void AddRows(Span2D<float> data, ICompositeBuffer<WeightedIndexList> output)
            {
                for(var i = 0; i < data.Height; i++)
                    output.Append(new WeightedIndexList(data.GetRowSpan(i)));
            }
        }

        /// <summary>
        /// Creates a byte block source from a stream
        /// </summary>
        /// <param name="stream"></param>
        /// <param name="id"></param>
        /// <returns></returns>
        public static IByteBlockSource AsDataBlock(this Stream stream, Guid? id = null) => new StreamDataBlock(id ?? Guid.NewGuid(), stream);

        /// <summary>
        /// Creates a hierarchical clustering strategy
        /// </summary>
        /// <param name="_"></param>
        /// <returns></returns>
        public static IClusteringStrategy NewHierarchicalClustering(this BrightDataContext _) => new Hierarchical();

        /// <summary>
        /// Creates a k means clustering strategy
        /// </summary>
        /// <param name="context"></param>
        /// <param name="maxIterations"></param>
        /// <returns></returns>
        public static IClusteringStrategy NewKMeansClustering(this BrightDataContext context, uint maxIterations = 1000) => new KMeans(context, maxIterations);

        /// <summary>
        /// Creates a new Non-Negative Matrix Factorisation clustering strategy
        /// </summary>
        /// <param name="context"></param>
        /// <param name="numIterations"></param>
        /// <param name="errorThreshold"></param>
        /// <param name="costFunction"></param>
        /// <returns></returns>
        public static IClusteringStrategy NewNNMFClustering(this BrightDataContext context, uint numIterations, float errorThreshold = 0.001f, ICostFunction<float>? costFunction = null) =>
            new NonNegativeMatrixFactorisation(context.LinearAlgebraProvider, numIterations, errorThreshold, costFunction);

        /// <summary>
        /// Hierarchical clustering successively finds the closest distance between pairs of centroids until k is reached
        /// </summary>
        /// <param name="data">The list of vectors to cluster</param>
        /// <param name="k">The number of clusters to find</param>
        /// <param name="metric"></param>
        /// <returns>A list of k clusters</returns>
        public static uint[][] HierarchicalCluster(this IReadOnlyVector<float>[] data, uint k, DistanceMetric metric = DistanceMetric.Euclidean)
        {
            var clusterer = new Hierarchical();
            return clusterer.Cluster(data, k, metric);
        }

        /// <summary>
        /// K Means uses coordinate descent and a distance metric between randomly selected centroids to cluster the data
        /// </summary>
        /// <param name="data">The list of vectors to cluster</param>
        /// <param name="context">Bright data context</param>
        /// <param name="k">The number of clusters to find</param>
        /// <param name="maxIterations">The maximum number of iterations</param>
        /// <param name="distanceMetric">Distance metric to use to compare centroids</param>
        /// <returns>A list of k clusters</returns>
        public static uint[][] KMeansCluster(this IReadOnlyVector<float>[] data, BrightDataContext context, uint k, uint maxIterations = 1000, DistanceMetric distanceMetric = DistanceMetric.Euclidean)
        {
            var kmeans = new KMeans(context, maxIterations);
            return kmeans.Cluster(data, k, distanceMetric);
        }

        /// <summary>
        /// Returns the distance between a query vector and the selected vectors in the vector store
        /// </summary>
        /// <param name="vectors">Vectors</param>
        /// <param name="vectorIndices">Vector indices within the store to use</param>
        /// <param name="query">Query vector</param>
        /// <param name="distanceMetric">Distance metric</param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public static unsafe SpanOwner<T> FindDistancesFromVectorsToQuery<T>(this IReadOnlyVectorStore<T> vectors, ReadOnlySpan<uint> vectorIndices, ReadOnlySpan<T> query, DistanceMetric distanceMetric)
            where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
        {
            var len = query.Length;
            var ret = SpanOwner<T>.Allocate(vectorIndices.Length);
            fixed(T* qPtr = query)
            fixed (T* retPtr = ret.Span) {
                var r = retPtr;
                var q = qPtr;
                vectors.ForEach(vectorIndices, (x, _, i) => {
                    r[i] = x.FindDistance(new ReadOnlySpan<T>(q, len), distanceMetric);
                });
            }
            return ret;
        }

        /// <summary>
        /// Invokes a 
        /// </summary>
        /// <param name="vectors"></param>
        /// <param name="callback"></param>
        /// <param name="ct"></param>
        /// <typeparam name="T"></typeparam>
        public static void ForEach<T>(this IReadOnlyVectorStore<T> vectors, IndexedSpanCallback<T> callback, CancellationToken ct = default)
            where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
        {
            vectors.ForEach((x, _) => callback(x), ct);
        }

        /// <summary>
        /// Passes each vector to the callback, possible in parallel
        /// </summary>
        /// <param name="vectors"></param>
        /// <param name="indices"></param>
        /// <param name="callback"></param>
        public static void ForEach<T>(this IReadOnlyVectorStore<T> vectors, ReadOnlySpan<uint> indices, IndexedSpanCallbackWithVectorIndex<T> callback)
            where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
        {
            vectors.ForEach(indices, (x, i, _) => callback(x, i));
        }

        /// <summary>
        /// Passes each vector to the callback, possible in parallel
        /// </summary>
        /// <param name="vectors"></param>
        /// <param name="indices"></param>
        /// <param name="callback"></param>
        public static void ForEach<T>(this IReadOnlyVectorStore<T> vectors, ReadOnlySpan<uint> indices, IndexedSpanCallback<T> callback)
            where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
        {
            vectors.ForEach(indices, (x, _, _) => callback(x));
        }

        /// <summary>
        /// Enumerates all values in the array, in sorted order
        /// </summary>
        /// <param name="array"></param>
        /// <typeparam name="T"></typeparam>
        /// <typeparam name="AT"></typeparam>
        /// <typeparam name="WT"></typeparam>
        /// <returns></returns>
        public static IEnumerable<T> EnumerateValues<T, AT, WT>(this AT array)
            where AT : IFixedSizeSortedArray<T, WT>
        {
            for (uint i = 0, len = array.Size; i < len; i++)
                yield return array[i].Value;
        }

        /// <summary>
        /// Creates a KD search tree from the vectors in the vector store
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="vectors"></param>
        /// <returns></returns>
        public static ISupportKnnSearch<T> KDTreeSearch<T>(this IReadOnlyVectorStore<T> vectors)
            where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
        {
            return new VectorKDTree<T>(vectors);
        }

        /// <summary>
        /// Creates a ball search tree from the vectors in the vector store
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="vectors"></param>
        /// <param name="distanceMetric">A metric-space distance (Euclidean, Manhattan or Angular) - ball pruning requires the triangle inequality. Defaults to Euclidean.</param>
        /// <returns></returns>
        /// <exception cref="NotSupportedException">Thrown when the distance metric does not satisfy the triangle inequality.</exception>
        public static ISupportKnnSearch<T> BallTreeSearch<T>(this IReadOnlyVectorStore<T> vectors, DistanceMetric distanceMetric = DistanceMetric.Euclidean)
            where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
        {
            return new VectorBallTree<T>(vectors, distanceMetric);
        }

        /// <summary>
        /// Binary search for a sorted list
        /// </summary>
        /// <param name="list"></param>
        /// <param name="value"></param>
        /// <param name="comparer"></param>
        /// <typeparam name="K"></typeparam>
        /// <typeparam name="V"></typeparam>
        /// <returns></returns>
        public static int BinarySearch<K, V>(this SortedList<K, V> list, K value, Func<K, K, int> comparer)
            where K : notnull
        {
            var lower = 0;
            var upper = list.Count - 1;
            var keys = list.Keys;

            while (lower <= upper)
            {
                var middle = lower + (upper - lower) / 2;
                var comparisonResult = comparer(value, keys[middle]);
                switch (comparisonResult) {
                    case < 0:
                        upper = middle - 1;
                        break;
                    case > 0:
                        lower = middle + 1;
                        break;
                    default:
                        return middle;
                }
            }

            return ~lower;
        }

        /// <summary>
        /// Binary search for a sorted list
        /// </summary>
        /// <param name="list"></param>
        /// <param name="value"></param>
        /// <typeparam name="K"></typeparam>
        /// <typeparam name="V"></typeparam>
        /// <returns></returns>
        public static int BinarySearch<K, V>(this SortedList<K, V> list, K value)
            where K : notnull
        {
            return BinarySearch(list, value, Comparer<K>.Default);
        }

        /// <summary>
        /// Binary search for a sorted list
        /// </summary>
        /// <param name="list"></param>
        /// <param name="value"></param>
        /// <param name="comparer"></param>
        /// <typeparam name="K"></typeparam>
        /// <typeparam name="V"></typeparam>
        /// <returns></returns>
        public static int BinarySearch<K, V>(this SortedList<K, V> list, K value, IComparer<K> comparer)
            where K : notnull
        {
            return list.BinarySearch(value, comparer.Compare);
        }
    }
}
