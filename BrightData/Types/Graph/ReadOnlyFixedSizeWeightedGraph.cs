using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using CommunityToolkit.HighPerformance;
using System.Threading.Tasks;
using BrightData.Types.Graph.Helper;
using BrightData.Types.Helper;

namespace BrightData.Types.Graph
{
    /// <summary>
    /// Fixed size weighted graph.
    /// </summary>
    /// <typeparam name="W"></typeparam>
    /// <typeparam name="AT"></typeparam>
    /// <typeparam name="T"></typeparam>
    /// <remarks>
    /// Creates a graph from an array of nodes.
    /// </remarks>
    /// <param name="nodes"></param>
    public readonly struct ReadOnlyFixedSizeWeightedGraph<T, W, AT>(FixedSizeWeightedGraphNode<T, W, AT>[] nodes) : IReadOnlyWeightedGraph<T, W>, IEquatable<ReadOnlyFixedSizeWeightedGraph<T, W, AT>>
        where T : unmanaged, IEquatable<T>, IHaveSingleIndex
        where W : unmanaged, IBinaryFloatingPointIeee754<W>, IMinMaxValue<W>
        where AT : unmanaged, IFixedSizeSortedArray<uint, W>
    {
        readonly FixedSizeWeightedGraphNode<T, W, AT>[] _nodes = nodes;

        /// <summary>
        /// Number of nodes in the graph.
        /// </summary>
        public uint Size => (uint)_nodes.Length;

        /// <inheritdoc />
        public RAT ProbabilisticSearch<RAT, CAT>(uint q, uint entryPoint, ICalculateNodeWeights<W> distanceCalculator)
            where RAT : struct, IFixedSizeSortedArray<uint, W>
            where CAT : struct, IFixedSizeSortedArray<uint, W>
        {
            return WeightedGraphHelper.SearchFixedSize<W, RAT, CAT>(q, entryPoint, Size, distanceCalculator, GetNeighbours);
        }

        /// <summary>
        /// Gets the neighbours for a node, sorted by distance.
        /// </summary>
        /// <param name="nodeIndex"></param>
        /// <returns></returns>
        public ReadOnlySpan<uint> GetNeighbours(uint nodeIndex) => _nodes[nodeIndex].NeighbourIndices;

        /// <inheritdoc />
        public IEnumerable<(uint NeighbourIndex, W Weight)> EnumerateNeighbours(uint nodeIndex) => _nodes[nodeIndex].WeightedNeighbours;

        /// <summary>
        /// Gets the weights for the node's neighbours.
        /// </summary>
        /// <param name="nodeIndex"></param>
        /// <returns></returns>
        public ReadOnlySpan<W> GetNeighbourWeights(uint nodeIndex) => _nodes[nodeIndex].NeighbourWeights;

        /// <summary>
        /// Enumerates the neighbour indices and their weights in ascending order.
        /// </summary>
        /// <param name="nodeIndex"></param>
        /// <returns></returns>
        public IEnumerable<(uint NeighbourIndex, W NeighbourWeight)> GetWeightedNeighbours(uint nodeIndex) => _nodes[nodeIndex].WeightedNeighbours;

        /// <summary>
        /// Adds a neighbour to a node in this graph's own copy of the node data. ToReadOnly deep copies
        /// the nodes (value types whose neighbour storage is inline), so this mutates only the read only
        /// graph's private copy and never the mutable graph it was created from. Mutation is deliberately
        /// not part of the read only interface - it belongs on IWeightedGraph.
        /// </summary>
        /// <param name="nodeIndex">Node index to add to</param>
        /// <param name="neighbourIndex">Index of the neighbour node</param>
        /// <param name="weight">Weight of the connection</param>
        /// <returns>True if the neighbour was added</returns>
        public bool AddNeighbour(uint nodeIndex, uint neighbourIndex, W weight) => _nodes[nodeIndex].TryAddNeighbour(neighbourIndex, weight);

        /// <inheritdoc />
        public IEnumerable<uint> DepthFirstSearch(uint startNodeIndex) => GraphHelper<ReadOnlyFixedSizeWeightedGraph<T, W, AT>>.DepthFirstSearch(ref Unsafe.AsRef(in this), startNodeIndex);

        /// <inheritdoc />
        public IEnumerable<uint> BreadthFirstSearch(uint startNodeIndex) => GraphHelper<ReadOnlyFixedSizeWeightedGraph<T, W, AT>>.BreadthFirstSearch(ref Unsafe.AsRef(in this), startNodeIndex);

        /// <inheritdoc />
        public T Get(uint nodeIndex) => _nodes[nodeIndex].Value;

        /// <inheritdoc />
        public uint GetNodeIndex(T node) => node.Index;

        /// <inheritdoc />
        public IEnumerable<uint> GetConnectedNodes(uint nodeIndex) => _nodes[nodeIndex].Neighbours;

        /// <summary>
        /// Builds a fixed-size weighted graph from a set of vectors by computing pairwise distances
        /// and connecting each node to its N closest neighbours.
        /// </summary>
        /// <param name="vectors">The source vectors to build the graph from.</param>
        /// <param name="distanceMetric">The distance metric to use for computing distances between vectors.</param>
        /// <param name="shortCircuitIfNodeNeighboursAreFull">If true, skip distance computation for nodes that already have full neighbour slots.</param>
        /// <param name="onNode">Optional callback invoked after each node is processed.</param>
        /// <returns>A new graph connecting each vector to its closest neighbours.</returns>
        [SkipLocalsInit]
        public static unsafe ReadOnlyFixedSizeWeightedGraph<GraphNodeIndex, W, AT> Build(
            IStoreVectors<W> vectors,
            DistanceMetric distanceMetric,
            bool shortCircuitIfNodeNeighboursAreFull = true,
            Action<uint>? onNode = null)
        {
            var size = vectors.Size;
            var distance = ArrayPool<W>.Shared.Rent((int)size);

            try
            {
                var ret = GC.AllocateUninitializedArray<FixedSizeWeightedGraphNode<GraphNodeIndex, W, AT>>((int)size);
                for (var i = 0U; i < size; i++)
                    ret[i] = new(new(i));

                for (var i = 0U; i < size; i++)
                {
                    // Process the node unless its neighbour slots are already full from reverse edges added
                    // while building other nodes. The threshold uses the node array's own capacity
                    // (MaxNeighbours, derived from AT) rather than a hardcoded array type so Build honours AT.
                    if (!shortCircuitIfNodeNeighboursAreFull || ret[i].NeighbourCount < ret[i].MaxNeighbours)
                    {
                        // find the distance between this node and each of its neighbours
                        fixed (W* dest = distance)
                        {
                            var destPtr = dest;
                            var currentIndex = i;
                            vectors.ForEach((x, j) =>
                            {
                                if (currentIndex != j)
                                    destPtr[j] = W.Abs(x.FindDistance(vectors[currentIndex], distanceMetric));
                            });
                        }

                        // find the top N closest neighbours, where N is the neighbour array's capacity (AT.MaxSize).
                        // The collector is a node whose Value is a sentinel that can never equal a real neighbour
                        // index, so TryAddNeighbour's self-loop guard never discards a legitimate candidate - a
                        // default Value (index 0) would wrongly reject neighbour 0 for every node.
                        var maxHeap = new FixedSizeWeightedGraphNode<GraphNodeIndex, W, AT>(new GraphNodeIndex(uint.MaxValue));
                        for (var j = 0; j < size; j++)
                        {
                            if (i == j)
                                continue;
                            var d = distance[j];
                            maxHeap.TryAddNeighbour((uint)j, d);
                        }

                        // connect the closest nodes
                        foreach (var (index, d) in maxHeap.WeightedNeighbours)
                        {
                            ret[index].TryAddNeighbour(i, d);
                            ret[i].TryAddNeighbour(index, d);
                        }
                    }

                    // Invoke the callback for every node, including short-circuited ones, so callers can rely
                    // on it for consistent per-node progress reporting.
                    onNode?.Invoke(i);
                }

                return new(ret);
            }
            finally
            {
                ArrayPool<W>.Shared.Return(distance);
            }
        }

        /// <summary>
        /// Writes the graph to disk.
        /// </summary>
        /// <param name="filePath"></param>
        public async Task WriteToDisk(string filePath)
        {
            using var fileHandle = File.OpenHandle(filePath, FileMode.Create, FileAccess.Write, FileShare.None, FileOptions.Asynchronous);
            await RandomAccess.WriteAsync(fileHandle, _nodes.AsMemory().AsBytes(), 0);
        }

        /// <summary>
        /// Loads a graph from disk.
        /// </summary>
        /// <param name="filePath"></param>
        /// <returns></returns>
        /// <exception cref="InvalidDataException">The file length is not an exact multiple of the node size,
        /// holds more nodes than can be addressed, or fewer bytes could be read than the file claims - any of
        /// which indicate a truncated or corrupt file.</exception>
        public static async Task<ReadOnlyFixedSizeWeightedGraph<T, W, AT>> LoadFromDisk(string filePath)
        {
            using var fileHandle = File.OpenHandle(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var nodeSize = Unsafe.SizeOf<FixedSizeWeightedGraphNode<T, W, AT>>();
            var length = RandomAccess.GetLength(fileHandle);
            // The on-disk format is a flat array of nodes with no header, so a length that is not an exact
            // multiple of the node size means the file was truncated mid-node or is otherwise corrupt.
            if (length % nodeSize != 0)
                throw new InvalidDataException($"Graph file '{filePath}' is {length} bytes, which is not an exact multiple of the {nodeSize}-byte node size; the file may be truncated or corrupt.");
            var nodeCount = length / nodeSize;
            if (nodeCount > int.MaxValue)
                throw new InvalidDataException($"Graph file '{filePath}' describes {nodeCount} nodes, which exceeds the maximum array length.");
            var ret = GC.AllocateUninitializedArray<FixedSizeWeightedGraphNode<T, W, AT>>((int)nodeCount);
            if (nodeCount > 0) {
                // Verify the full buffer was populated; a short read would otherwise leave trailing nodes
                // holding uninitialised (garbage) memory.
                var bytesRead = await RandomAccess.ReadAsync(fileHandle, ret.AsMemory().AsBytes(), 0);
                if (bytesRead != length)
                    throw new InvalidDataException($"Graph file '{filePath}' reported {length} bytes but only {bytesRead} could be read; the file may be truncated.");
            }
            return new(ret);
        }

        /// <inheritdoc />
        public bool Equals(ReadOnlyFixedSizeWeightedGraph<T, W, AT> other) => _nodes.AsSpan().SequenceEqual(other._nodes);

        /// <inheritdoc />
        public override bool Equals(object? obj) => obj is ReadOnlyFixedSizeWeightedGraph<T, W, AT> other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode()
        {
            // Hash the node contents rather than the array reference so the result stays consistent with
            // Equals (which uses content-based SequenceEqual): two graphs that compare equal must hash
            // equal, otherwise the type is unsafe as a dictionary/hash-set key. FixedSizeWeightedGraphNode
            // is a record struct whose equality covers its value and neighbours, so combining the per-node
            // hash codes matches Equals.
            var nodes = _nodes.AsSpan();
            var hash = new HashCode();
            for (var i = 0; i < nodes.Length; i++)
                hash.Add(nodes[i].GetHashCode());
            return hash.ToHashCode();
        }

        /// <summary>
        /// Compares two graphs for equality.
        /// </summary>
        public static bool operator ==(ReadOnlyFixedSizeWeightedGraph<T, W, AT> left, ReadOnlyFixedSizeWeightedGraph<T, W, AT> right) => left.Equals(right);

        /// <summary>
        /// Compares two graphs for inequality.
        /// </summary>
        public static bool operator !=(ReadOnlyFixedSizeWeightedGraph<T, W, AT> left, ReadOnlyFixedSizeWeightedGraph<T, W, AT> right) => !left.Equals(right);
    }
}
