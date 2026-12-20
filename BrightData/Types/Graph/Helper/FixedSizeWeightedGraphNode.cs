using System;
using System.Collections.Generic;
using System.Numerics;

namespace BrightData.Types.Graph.Helper
{
    /// <summary>
    /// A graph node with a (fixed size) maximum number of neighbours
    /// NOTE: this should not be readonly, as it is mutable
    /// </summary>
    public record struct FixedSizeWeightedGraphNode<T, W, AT>(T Value) : IWeightedGraphNode<T, W>, IComparable<FixedSizeWeightedGraphNode<T, W, AT>>
        where T : unmanaged, IHaveSingleIndex
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
        where AT : unmanaged, IFixedSizeSortedArray<uint, W>
    {
        AT _neighbours = new();

        /// <inheritdoc />
        public uint Index => Value.Index;

        /// <summary>
        /// Max number of neighbours
        /// </summary>
        public int MaxNeighbours => _neighbours.MaxSize;

        /// <summary>
        /// Current number of neighbours
        /// </summary>
        public byte NeighbourCount => _neighbours.Size;

        /// <summary>
        /// The smallest neighbour weight
        /// </summary>
        public W MinWeight => _neighbours.MinWeight;

        /// <summary>
        /// The largest neighbour weight
        /// </summary>
        public W MaxWeight => _neighbours.MaxWeight;

        /// <summary>
        /// The index of the neighbour with the smallest weight. Returns 0 when there are no neighbours - note 0 is
        /// also a valid neighbour index, so check <see cref="NeighbourCount"/> first to disambiguate the empty case.
        /// </summary>
        public uint MinNeighbourIndex
        {
            get
            {
                _neighbours.TryGetMinValue(out var index);
                return index;
            }
        }

        /// <summary>
        /// The index of the neighbour with the largest weight. Returns 0 when there are no neighbours - note 0 is
        /// also a valid neighbour index, so check <see cref="NeighbourCount"/> first to disambiguate the empty case.
        /// </summary>
        public uint MaxNeighbourIndex
        {
            get
            {
                _neighbours.TryGetMaxValue(out var index);
                return index;
            }
        }

        /// <summary>
        /// Sorted list of neighbour indices
        /// </summary>
        public ReadOnlySpan<uint> NeighbourIndices => _neighbours.Values;

        /// <summary>
        /// Sorted list of neighbour weights
        /// </summary>
        public ReadOnlySpan<W> NeighbourWeights => _neighbours.Weights;

        /// <summary>
        /// Tries to add a new neighbour
        /// </summary>
        /// <param name="index">Index of neighbour</param>
        /// <param name="weight">Neighbour weight</param>
        public bool TryAddNeighbour(uint index, W weight)
        {
            if(index != Value.Index)
                return _neighbours.TryAdd(index, weight);
            return false;
        }

        /// <summary>
        /// Removes a neighbour at the specified position
        /// </summary>
        /// <param name="position">Position of neighbour to remove</param>
        /// <returns>The index of the removed neighbour</returns>
        public uint RemoveAt(byte position) => _neighbours.RemoveAt(position);

        /// <summary>
        /// Returns a neighbour weight
        /// </summary>
        /// <param name="position">Position of neighbour to return</param>
        public (uint NeighbourIndex, W NeighbourWeight) this[uint position] => _neighbours[position];

        /// <inheritdoc />
        public IEnumerable<(uint Index, W Weight)> WeightedNeighbours => _neighbours.Elements;

        /// <summary>
        /// Ordered span of neighbours by weight
        /// </summary>
        public ReadOnlySpan<uint> NeighbourSpan => _neighbours.Values;

        /// <summary>
        /// Enumerates the neighbours by weight
        /// </summary>
        public IEnumerable<uint> Neighbours
        {
            get
            {
                for (byte i = 0, len = _neighbours.Size; i < len; i++) {
                    yield return _neighbours.Values[i];
                }
            }
        }

        /// <inheritdoc />
        public int CompareTo(FixedSizeWeightedGraphNode<T, W, AT> other) => Value.Index.CompareTo(other.Value.Index);

        /// <inheritdoc />
        public override string ToString() => $"{Value}: {_neighbours}";
    }
}
