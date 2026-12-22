using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using BrightData.Analysis;
using BrightData.Helper;
using BrightData.LinearAlgebra.ReadOnly;
using CommunityToolkit.HighPerformance;
using CommunityToolkit.HighPerformance.Buffers;

namespace BrightData.Types
{
    /// <summary>
    /// A list of weighted indices is a sparse vector
    /// </summary>
    /// <remarks>
    /// The constructors that accept a <see cref="ReadOnlyMemory{T}"/> retain it by reference, so the
    /// underlying data must not be mutated after construction. The constructors that accept an array
    /// copy it defensively.
    /// </remarks>
    public readonly struct WeightedIndexList :
        IHaveIndices,
        IAmSerializable,
        IEquatable<WeightedIndexList>,
        IHaveDataAsReadOnlyByteSpan,
        IHaveSize,
        IHaveSpanOf<WeightedIndexList.Item>,
        IHaveReadOnlyContiguousMemory<WeightedIndexList.Item>,
        IHaveMemory<WeightedIndexList.Item>
    {
        readonly ReadOnlyMemory<Item> _indices;

        /// <summary>
        /// Empty weighted index list
        /// </summary>
        public static readonly WeightedIndexList Empty = new();

        /// <summary>
        /// Creates a weighted index list from an array of indices. The array is copied, so later
        /// mutations by the caller do not affect this list.
        /// </summary>
        /// <param name="indices">Weighted indices</param>
        public WeightedIndexList(params Item[] indices) => _indices = (Item[])indices.Clone();

        /// <summary>
        /// Creates a weighted index list from a buffer of items. The memory is retained by reference,
        /// so it must not be mutated after construction.
        /// </summary>
        /// <param name="indices"></param>
        public WeightedIndexList(ReadOnlyMemory<Item> indices) => _indices = indices;

        /// <summary>
        /// Creates a weighted index list from a byte span
        /// </summary>
        /// <param name="data"></param>
        public WeightedIndexList(ReadOnlySpan<byte> data)
        {
            _indices = data.Cast<byte, Item>().ToArray();
        }

        /// <summary>
        /// Creates a weighted index list from a span of floats
        /// </summary>
        /// <param name="data"></param>
        public WeightedIndexList(ReadOnlySpan<float> data)
        {
            var list = new List<Item>();
            uint index = 0;
            foreach (var item in data)
            {
                if (Math<float>.IsNotZero(item))
                    list.Add(new(index, item));
                ++index;
            }
            _indices = list.ToArray();
        }

        /// <summary>
        /// Weighted indices
        /// </summary>
        public IEnumerable<Item> Indices
        {
            get
            {
                for (var i = 0; i < _indices.Length; i++)
                    yield return _indices.Span[i];
            }
        }

        /// <summary>
        /// Returns a span of the weighted indices
        /// </summary>
        /// <returns></returns>
        public ReadOnlySpan<Item> AsSpan() => _indices.Span;

        /// <summary>
        /// An item within a weighted index list
        /// </summary>
        /// <remarks>
        /// The explicit sequential layout guarantees that the binary serialisation of spans of items
        /// (see <see cref="WeightedIndexList.WriteTo(BinaryWriter)"/>) produces a stable byte layout.
        /// Equality is exact - weights are compared bitwise - consistent with the byte-exact equality
        /// used by <see cref="WeightedIndexList.Equals(WeightedIndexList)"/>.
        /// </remarks>
        [StructLayout(LayoutKind.Sequential)]
        public readonly record struct Item(uint Index, float Weight)
        {
            /// <inheritdoc />
            public override string ToString() => $"{Index}:{Weight}";

            /// <inheritdoc />
            public override int GetHashCode() => HashCode.Combine(Index, Weight == 0f ? 0f : Weight);

            /// <inheritdoc />
            public bool Equals(Item other) => Index == other.Index && Weight == other.Weight;
        }

        /// <summary>
        /// Index iterator
        /// </summary>
        public ref struct ItemIterator
        {
            /// <summary>
            /// Returned by reference from <see cref="Current"/> when the iterator is positioned
            /// outside the list (i.e. before the first <see cref="MoveNext"/> or after the last)
            /// </summary>
            static readonly Item _default = default;

            readonly ReadOnlySpan<Item> _items;
            int _pos = -1;

            internal ItemIterator(ReadOnlySpan<Item> items) => _items = items;

            /// <summary>
            /// Current item. Returns a default item when the iterator is positioned outside the
            /// list (i.e. before the first <see cref="MoveNext"/> or after the last).
            /// </summary>
            public readonly ref readonly Item Current
            {
                get
                {
                    if (_pos >= 0 && _pos < _items.Length)
                        return ref _items[_pos];
                    return ref _default;
                }
            }

            /// <summary>
            /// Advances the iterator
            /// </summary>
            /// <returns></returns>
            public bool MoveNext() => ++_pos < _items.Length;

            /// <summary>
            /// Get enumerator
            /// </summary>
            /// <returns></returns>
            public readonly ItemIterator GetEnumerator() => this;
        }

        /// <summary>
        /// Enumerates the weighted indices in the list
        /// </summary>
        /// <returns></returns>
        public ItemIterator GetEnumerator() => new(_indices.Span);

        /// <summary>
        /// Creates a new weighted index list
        /// </summary>
        /// <param name="indexList">Weighted indices</param>
        /// <returns></returns>
        public static WeightedIndexList Create(params Item[] indexList) => Merge(indexList.AsSpan());

        /// <summary>
        /// Creates a new weighted index list
        /// </summary>
        /// <param name="indexList">Weighted indices</param>
        /// <returns></returns>
        public static WeightedIndexList Create(ReadOnlySpan<Item> indexList) => Merge(indexList);

        /// <summary>
        /// Creates a new weighted index list
        /// </summary>
        /// <param name="indexList">Weighted indices</param>
        /// <returns></returns>
        public static WeightedIndexList Create(IEnumerable<Item> indexList) => Merge(indexList);

        /// <summary>
        /// Creates a new weighted index list
        /// </summary>
        /// <param name="indexList">Weighted indices</param>
        /// <returns></returns>
        public static WeightedIndexList Create(params (uint Index, float Weight)[] indexList) =>
            Merge(indexList.Select(d => new Item(d.Index, d.Weight)));

        /// <summary>
        /// Creates a new weighted index list
        /// </summary>
        /// <param name="indexList">Weighted indices</param>
        /// <returns></returns>
        public static WeightedIndexList Create(IEnumerable<(uint Index, float Weight)> indexList) =>
            Merge(indexList.Select(d => new Item(d.Index, d.Weight)));

        /// <summary>
        /// The number of items in the list
        /// </summary>
        public uint Size => (uint)_indices.Length;

        /// <summary>
        /// Returns the indices
        /// </summary>
        public ReadOnlyMemory<Item> ReadOnlyMemory => _indices;

        /// <summary>
        /// ToString override
        /// </summary>
        public override string ToString()
        {
            if (Size < 32)
            {
                var indices = string.Join('|', Indices);
                return $"WeightedIndexList - {indices}";
            }
            return $"WeightedIndexList ({Size} indices)";
        }

        /// <inheritdoc />
        public void Initialize(BrightDataContext context, BinaryReader reader)
        {
            var len = reader.ReadInt32();
            if (len < 0)
                throw new InvalidDataException($"Invalid weighted index list length: {len}");
            ref var array = ref Unsafe.AsRef(in _indices);
            array = reader.BaseStream.ReadArray<Item>(len);
        }

        /// <summary>
        /// Merges a sequence of weighted index lists into one list
        /// </summary>
        /// <param name="lists">Lists to merge</param>
        /// <param name="mergeOperation">How to merge item weights</param>
        /// <returns></returns>
        public static WeightedIndexList Merge(IEnumerable<WeightedIndexList> lists, AggregationType mergeOperation = AggregationType.Sum) => Merge(lists.SelectMany(x => x.Indices), mergeOperation);

        /// <summary>
        /// Merges a sequence of weighted index items into one list. The result is sorted by index so
        /// that lists with the same contents always have the same canonical form.
        /// </summary>
        /// <param name="items">Lists to merge</param>
        /// <param name="mergeOperation">How to merge item weights</param>
        /// <returns></returns>
        [OverloadResolutionPriority(1)]
        public static WeightedIndexList Merge(IEnumerable<Item> items, AggregationType mergeOperation = AggregationType.Sum)
        {
            var itemWeights = new Dictionary<uint, List<float>>();
            foreach (var (index, weight) in items) {
                if (!itemWeights.TryGetValue(index, out var weights))
                    itemWeights.Add(index, weights = []);
                weights.Add(weight);
            }

            return CreateFromWeightGroups(itemWeights, mergeOperation);
        }

        /// <summary>
        /// Merges a sequence of weighted index items into one list. The result is sorted by index so
        /// that lists with the same contents always have the same canonical form.
        /// </summary>
        /// <param name="items">Lists to merge</param>
        /// <param name="mergeOperation">How to merge item weights</param>
        /// <returns></returns>
        [OverloadResolutionPriority(2)]
        public static WeightedIndexList Merge(ReadOnlySpan<Item> items, AggregationType mergeOperation = AggregationType.Sum)
        {
            var itemWeights = new Dictionary<uint, List<float>>();
            foreach (var (index, weight) in items) {
                if (!itemWeights.TryGetValue(index, out var weights))
                    itemWeights.Add(index, weights = []);
                weights.Add(weight);
            }

            return CreateFromWeightGroups(itemWeights, mergeOperation);
        }

        /// <summary>
        /// Builds a weighted index list from grouped weights, sorted by index
        /// </summary>
        static WeightedIndexList CreateFromWeightGroups(Dictionary<uint, List<float>> itemWeights, AggregationType mergeOperation)
        {
            var items = new Item[itemWeights.Count];
            var i = 0;
            foreach (var (index, weights) in itemWeights)
                items[i++] = new Item(index, mergeOperation.Aggregate(weights));

            Array.Sort(items, static (a, b) => a.Index.CompareTo(b.Index));
            return new WeightedIndexList((ReadOnlyMemory<Item>)items);
        }

        /// <summary>
        /// Writes the data to an XML writer
        /// </summary>
        /// <param name="name">The name to give the data</param>
        /// <param name="writer">The writer to write to</param>
        public void WriteTo(string? name, XmlWriter writer)
        {
            writer.WriteStartElement(name ?? "weighted-index-list");

            writer.WriteValue(string.Join("|", Indices
                .OrderBy(d => d.Index)
                .Select(c => $"{c.Index}:{c.Weight}")
            ));
            writer.WriteEndElement();
        }

        /// <summary>
        /// Writes the data to a binary writer
        /// </summary>
        /// <param name="writer"></param>
        public unsafe void WriteTo(BinaryWriter writer)
        {
            writer.Write((int)Size);
            fixed (Item* ptr = _indices.Span)
            {
                writer.Write(new ReadOnlySpan<byte>(ptr, _indices.Length * sizeof(Item)));
            }
        }

        /// <summary>
        /// Converts the weighted index list to XML
        /// </summary>
        public string ToXml()
        {
            var sb = new StringBuilder();
            var settings = new XmlWriterSettings
            {
                OmitXmlDeclaration = true,
                Encoding = Encoding.UTF8
            };
            // the writer must be disposed so that buffered xml is flushed to the string builder.
            // the scope is explicit because a `using var` would only dispose (and flush) after
            // the return value was read, producing an empty string
            using (var writer = XmlWriter.Create(sb, settings)) {
                WriteTo(null, writer);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Converts the weighted index-list to an unweighted index-list (only those indices whose weight is not zero)
        /// </summary>
        /// <returns></returns>
        public IndexList AsIndexList() => IndexList.Create([.. Indices.Where(ind => Math<float>.IsNotZero(ind.Weight)).Select(ind => ind.Index)]);

        IEnumerable<uint> IHaveIndices.Indices => Indices.Select(ind => ind.Index);

        /// <summary>
        /// Builds a map of index to total weight, summing the weights of any duplicate indices
        /// </summary>
        Dictionary<uint, float> BuildWeightMap()
        {
            var ret = new Dictionary<uint, float>();
            foreach (ref readonly var item in _indices.Span)
                ret[item.Index] = ret.GetValueOrDefault(item.Index) + item.Weight;
            return ret;
        }

        /// <summary>
        /// Dot product of this combined with the other weighted index list
        /// </summary>
        /// <param name="other">Other weighted index list</param>
        public float Dot(WeightedIndexList other)
        {
            var ret = 0f;
            var otherTable = other.BuildWeightMap();
            foreach (ref readonly var item in ReadOnlySpan)
            {
                if (otherTable.TryGetValue(item.Index, out var otherWeight))
                    ret += otherWeight * item.Weight;
            }
            return ret;
        }

        /// <summary>
        /// Magnitude of weights
        /// </summary>
        public float Magnitude
        {
            get
            {
                if (Size == 0)
                    return 0f;
                var sum = 0f;
                foreach (ref readonly var item in _indices.Span)
                    sum += item.Weight * item.Weight;
                return Math<float>.Sqrt(sum);
            }
        }

        /// <summary>
        /// Cosine similarity between this and another weighted index list. Returns 0 if either
        /// list has zero magnitude.
        /// </summary>
        /// <param name="other">Other list to compare</param>
        /// <returns></returns>
        public float CosineSimilarity(WeightedIndexList other)
        {
            var magnitude = Magnitude;
            var otherMagnitude = other.Magnitude;
            if (Math<float>.IsZero(magnitude) || Math<float>.IsZero(otherMagnitude))
                return 0f;
            return Dot(other) / (magnitude * otherMagnitude);
        }

        /// <summary>
        /// Calculates the euclidean distance between this and another weighted index list.
        /// Duplicate indices are treated as summed weights.
        /// </summary>
        /// <param name="other">Other list to compare</param>
        /// <returns></returns>
        public float EuclideanDistance(WeightedIndexList other)
        {
            var map1 = BuildWeightMap();
            var map2 = other.BuildWeightMap();
            var sum = 0f;

            foreach (var (index, weight) in map1) {
                var diff = weight - map2.GetValueOrDefault(index);
                sum += diff * diff;
            }

            foreach (var (index, weight) in map2)
                if (!map1.ContainsKey(index))
                    sum += weight * weight;

            return MathF.Sqrt(sum);
        }

        /// <summary>
        /// Returns the greatest weight in the list, or NaN if the list is empty. Prefer
        /// <see cref="TryGetMaxWeight"/> when the list may be empty.
        /// </summary>
        public float GetMaxWeight() => TryGetMaxWeight(out var max) ? max : float.NaN;

        /// <summary>
        /// Gets the greatest weight in the list
        /// </summary>
        /// <param name="maxWeight">The greatest weight, when true is returned</param>
        /// <returns>True if the list contains at least one item</returns>
        public bool TryGetMaxWeight(out float maxWeight)
        {
            maxWeight = 0f;
            var span = _indices.Span;
            if (span.Length == 0)
                return false;

            maxWeight = span[0].Weight;
            for (var i = 1; i < span.Length; i++)
                if (span[i].Weight > maxWeight)
                    maxWeight = span[i].Weight;
            return true;
        }

        /// <summary>
        /// Computes the weighted jaccard similarity between this and another weighted index list,
        /// defined as the sum of the minimum weights over the sum of the maximum weights for each
        /// index. Duplicate indices are treated as summed weights.
        /// </summary>
        /// <param name="other">Other list to compare</param>
        public float JaccardSimilarity(WeightedIndexList other)
        {
            var map1 = BuildWeightMap();
            var map2 = other.BuildWeightMap();
            float intersection = 0f, union = 0f;

            foreach (var (index, weight) in map1) {
                if (map2.TryGetValue(index, out var otherWeight)) {
                    intersection += Math.Min(weight, otherWeight);
                    union += Math.Max(weight, otherWeight);
                } else {
                    union += weight;
                }
            }

            foreach (var (index, weight) in map2)
                if (!map1.ContainsKey(index))
                    union += weight;

            if (Math<float>.IsNotZero(union))
                return intersection / union;

            return 0f;
        }

        /// <summary>
        /// Converts to a vector
        /// </summary>
        /// <param name="maxIndex">Inclusive highest index to copy (optional); duplicate indices are treated as summed weights</param>
        /// <returns></returns>
        public ReadOnlyVector<float> AsDense(uint? maxIndex = null)
        {
            var indices = new Dictionary<uint, float>();
            var max = uint.MinValue;

            foreach (ref readonly var item in _indices.Span)
            {
                if (maxIndex.HasValue && item.Index > maxIndex.Value)
                    continue;

                if (item.Index > max)
                    max = item.Index;
                indices[item.Index] = indices.GetValueOrDefault(item.Index) + item.Weight;
            }

            var size = maxIndex.HasValue ? maxIndex.Value + 1 : (indices.Count > 0 ? max + 1 : 0);
            return new ReadOnlyVector<float>(size, i => indices.GetValueOrDefault(i, 0f));
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            var hashCode = new HashCode();
            foreach (var item in _indices.Span)
                hashCode.Add(item);
            return hashCode.ToHashCode();
        }

        /// <summary>
        /// Returns a new weighted index list with unique indices - duplicate values are aggregated
        /// according to the specified aggregation type. The result is sorted by index.
        /// </summary>
        /// <returns>New weighted index list with unique indices</returns>
        public WeightedIndexList Unique(AggregationType type = AggregationType.Sum)
        {
            var itemWeights = new Dictionary<uint, List<float>>();
            foreach (ref readonly var item in _indices.Span) {
                if (!itemWeights.TryGetValue(item.Index, out var weights))
                    itemWeights.Add(item.Index, weights = []);
                weights.Add(item.Weight);
            }

            return CreateFromWeightGroups(itemWeights, type);
        }

        /// <summary>
        /// Creates a new weighted index list with each item normalised with the normalisation model
        /// </summary>
        /// <param name="model">Normalisation model</param>
        /// <returns></returns>
        public WeightedIndexList Normalize(NormalisationModel model)
        {
            return Create(Indices.Select(x => x with { Weight = (float)model.Normalize(x.Weight) }));
        }

        /// <summary>
        /// All weights
        /// </summary>
        public IEnumerable<float> Weights => Indices.Select(d => d.Weight);

        /// <inheritdoc />
        public bool Equals(WeightedIndexList other) => DataAsBytes.SequenceEqual(other.DataAsBytes);

        /// <inheritdoc />
        public ReadOnlySpan<Item> GetSpan(ref SpanOwner<Item> temp, out bool wasTempUsed)
        {
            wasTempUsed = false;
            return _indices.Span;
        }

        /// <inheritdoc />
        public override bool Equals(object? obj)
        {
            return obj is WeightedIndexList other && Equals(other);
        }

        /// <summary>
        /// Structural equality operator
        /// </summary>
        /// <param name="lhs"></param>
        /// <param name="rhs"></param>
        /// <returns></returns>
        public static bool operator ==(WeightedIndexList lhs, WeightedIndexList rhs) => lhs.Equals(rhs);

        /// <summary>
        /// Structural inequality operator
        /// </summary>
        /// <param name="lhs"></param>
        /// <param name="rhs"></param>
        /// <returns></returns>
        public static bool operator !=(WeightedIndexList lhs, WeightedIndexList rhs) => !lhs.Equals(rhs);

        /// <inheritdoc />
        public ReadOnlySpan<byte> DataAsBytes => _indices.Span.AsBytes();

        /// <inheritdoc />
        public ReadOnlySpan<Item> ReadOnlySpan => _indices.Span;

        /// <inheritdoc />
        public ReadOnlyMemory<Item> ContiguousMemory => _indices;
    }
}
