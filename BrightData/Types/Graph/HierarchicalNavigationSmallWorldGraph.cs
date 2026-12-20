using System;
using System.Buffers;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace BrightData.Types.Graph
{
    /// <summary>
    /// A hierarchical navigation small world (HNSW) graph that uses multiple sub-graphs as a skip list
    /// for efficient approximate nearest neighbour search.
    /// </summary>
    /// <param name="context">Data context for creating distributions.</param>
    /// <param name="maxLayers">Maximum number of layers in the graph (upper bound on node levels).</param>
    /// <param name="ml">ML multiplier controlling the level distribution. Standard HNSW uses 1/M where M is the max connections per layer.</param>
    /// <typeparam name="T">Type of node value; must be unmanaged and have a single index.</typeparam>
    /// <typeparam name="W">Type of weight; must be an IEEE 754 binary floating-point number.</typeparam>
    /// <typeparam name="AT">Array type used for upper layers (fixed-size sorted array of neighbours).</typeparam>
    /// <typeparam name="BLAT">Array type used for the base layer (fixed-size sorted array of neighbours).</typeparam>
    public class HierarchicalNavigationSmallWorldGraph<T, W, AT, BLAT>(BrightDataContext context, int maxLayers, W ml)
        where T : unmanaged, IHaveSingleIndex
        where W : unmanaged, INumber<W>, IMinMaxValue<W>, IBinaryFloatingPointIeee754<W>
        where AT : unmanaged, IFixedSizeSortedArray<uint, W>
        where BLAT : unmanaged, IFixedSizeSortedArray<uint, W>
    {
        readonly record struct NodeIndex(T Value, uint LayerIndex) : IHaveSingleIndex
        {
            public uint Index => Value.Index;
        }

        readonly IContinuousDistribution<W> _distribution = CreateDistribution(context, ml);
        readonly IWeightedGraph<NodeIndex, W>[] _layers = CreateLayers(maxLayers);
        NodeIndex? _entryPoint = null;
        // Highest node index added so far. BreadthFirstSearch sizes its visited set from this so the
        // traversal stays correct even when node indices are sparse rather than dense in [0, Size).
        uint _maxNodeIndex;

        /// <summary>
        /// Validates the level multiplier and builds the exponential distribution used to sample node levels.
        /// </summary>
        /// <remarks>
        /// ExponentialDistribution is parameterised by the rate lambda (mean = 1/lambda, sample = -ln(U)/lambda),
        /// but HNSW's mL is a level *multiplier* (level = floor(-ln(U) * mL)), so the reciprocal is passed to
        /// preserve the original -ln(U) * mL behaviour. A non-positive multiplier would make that reciprocal
        /// divide by zero (or invert the level distribution), so it is rejected up front.
        /// </remarks>
        static IContinuousDistribution<W> CreateDistribution(BrightDataContext context, W ml)
        {
            if (ml <= W.Zero)
                throw new ArgumentOutOfRangeException(nameof(ml), "The level multiplier must be greater than zero.");
            return context.CreateExponentialDistribution<W>(W.One / ml);
        }

        /// <summary>
        /// Builds the per-layer graphs. Layer 0 uses the base-layer neighbour array type (BLAT); upper layers
        /// use AT. Rejects a non-positive layer count, which would otherwise produce an unusable empty graph.
        /// </summary>
        static IWeightedGraph<NodeIndex, W>[] CreateLayers(int maxLayers)
        {
            if (maxLayers <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxLayers), "At least one layer is required.");
            return [.. Enumerable.Range(0, maxLayers)
                .Select(i => (IWeightedGraph<NodeIndex, W>)(i == 0
                    ? new FixedSizeWeightedGraph<NodeIndex, W, BLAT>()
                    : new FixedSizeWeightedGraph<NodeIndex, W, AT>()
                ))
            ];
        }

        /// <summary>
        /// Adds a single new node to the graph.
        /// </summary>
        /// <param name="distanceCalculator">Calculator for computing distances (weights) between nodes.</param>
        /// <param name="value">The node value to add.</param>
        [SkipLocalsInit]
        public void Add(ICalculateNodeWeights<W> distanceCalculator, T value)
        {
            Span<(uint, W)> newNodeNeighbours = stackalloc (uint, W)[32];
            AddNode(distanceCalculator, value, newNodeNeighbours);
        }

        /// <summary>
        /// Adds multiple new nodes to the graph from a span (zero-copy).
        /// </summary>
        /// <param name="distanceCalculator">Calculator for computing distances (weights) between nodes.</param>
        /// <param name="values">Span of node values to add.</param>
        public void Add(ICalculateNodeWeights<W> distanceCalculator, ReadOnlySpan<T> values)
        {
            Span<(uint, W)> newNodeNeighbours = stackalloc (uint, W)[32];
            for (var i = 0; i < values.Length; i++)
                AddNode(distanceCalculator, values[i], newNodeNeighbours);
        }

        [SkipLocalsInit]
        void AddNode(ICalculateNodeWeights<W> distanceCalculator, T value, Span<(uint, W)> newNodeNeighbours)
        {
            if (value.Index > _maxNodeIndex)
                _maxNodeIndex = value.Index;
            var entryPoint = _entryPoint;
            var level = GetRandomLevel();

            // zoom in from the current entry point toward the target level
            uint? entryPointLevel = null;
            if (entryPoint is not null) {
                entryPointLevel = entryPoint.Value.LayerIndex;
                for (var i = entryPointLevel.Value; i > level; i--) {
                    var layer = _layers[i];
                    var w = layer.ProbabilisticSearch<FixedSizeSortedAscending1Array<uint, W>, AT>(value.Index, entryPoint.Value.Index, distanceCalculator);
                    w.TryGetMinValue(out var minNeighbour);
                    entryPoint = layer.Get(minNeighbour);
                }
            }

            // add node to layers: upper layers (no neighbours), then lower layers (with neighbours)
            var from = Math.Min(level, entryPoint?.LayerIndex ?? int.MaxValue);
            for (var i = level; i > from; i--)
                _layers[i].Add(new NodeIndex(value, (uint)i));
            for (var i = from; i >= 0; i--) {
                var layer = _layers[i];
                var newNodeIndex = 0;
                if (entryPoint is not null) {
                    var w = layer.ProbabilisticSearch<AT, BLAT>(value.Index, entryPoint.Value.Index, distanceCalculator);
                    foreach (var (ni, nw) in w.Elements) {
                        // Guard the scratch buffer: the search result is an AT whose MaxSize (a byte) could exceed
                        // the fixed stackalloc size for a custom IFixedSizeSortedArray implementation. The reverse
                        // edge is still added to the layer; only the new node's own neighbour list is truncated.
                        if (newNodeIndex >= newNodeNeighbours.Length)
                            break;
                        // only record edge if bidirectional connection succeeds
                        if (layer.AddNeighbour(ni, value.Index, nw))
                            newNodeNeighbours[newNodeIndex++] = (ni, nw);
                    }
                }
                layer.Add(new NodeIndex(value, (uint)i), newNodeNeighbours[..newNodeIndex]);
            }

            if (!entryPointLevel.HasValue || level > entryPointLevel.Value)
                _entryPoint = _layers[level].Get(value.Index);
        }

        /// <summary>
        /// Performs a K nearest neighbour search (probabilistic) for the given query index.
        /// </summary>
        /// <param name="q">The query node index.</param>
        /// <param name="distanceCalculator">Calculator for computing distances (weights) between nodes.</param>
        /// <returns>A fixed-size sorted array of nearest neighbours and their weights.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the graph contains no nodes.</exception>
        public AT KnnSearch(uint q, ICalculateNodeWeights<W> distanceCalculator)
        {
            var entryPoint = _entryPoint ?? throw new InvalidOperationException("Cannot perform KNN search on an empty graph. Add nodes first.");
            for (var i = (int)entryPoint.LayerIndex; i > 0; i--) {
                var layer = _layers[i];
                var w = layer.ProbabilisticSearch<AT, BLAT>(q, entryPoint.Index, distanceCalculator);
                w.TryGetMinValue(out var minNeighbour);
                entryPoint = layer.Get(minNeighbour);
            }
            return _layers[0].ProbabilisticSearch<AT, BLAT>(q, entryPoint.Index, distanceCalculator);
        }

        /// <summary>
        /// Performs a breadth-first search on the base layer (layer 0) starting from the given node index.
        /// The traversal queue is rented from <see cref="ArrayPool{T}"/> to minimise allocations; the visited
        /// set is a <see cref="BitArray"/> sized to cover the highest node index so the traversal stays correct
        /// when node indices are sparse rather than dense in [0, Size).
        /// </summary>
        /// <param name="index">The start node index.</param>
        /// <returns>An enumerable of neighbour index and weight pairs discovered by the BFS.</returns>
        public IEnumerable<(uint NeighbourIndex, W Weight)> BreadthFirstSearch(uint index)
        {
            // Size the visited set from the highest node index seen (covers sparse indices) and the query index.
            var visitedLength = (int)Math.Min(Math.Max((long)_maxNodeIndex, (long)index) + 1, int.MaxValue);
            var queue = ArrayPool<uint>.Shared.Rent(32);
            var visited = new BitArray(visitedLength);
            int head = 0, tail = 0;

            try {
                queue[tail++] = index;
                visited.Set((int)index, true);
                var layer = _layers[0];

                while (head < tail) {
                    var current = queue[head++];

                    // grow the queue if it filled up
                    if (tail >= queue.Length)
                        queue = ExpandQueue(queue, tail);

                    foreach (var neighbour in layer.EnumerateNeighbours(current)) {
                        if (visited.Get((int)neighbour.NeighbourIndex))
                            continue;
                        visited.Set((int)neighbour.NeighbourIndex, true);

                        if (tail >= queue.Length)
                            queue = ExpandQueue(queue, tail);
                        queue[tail++] = neighbour.NeighbourIndex;
                        yield return neighbour;
                    }
                }
            }
            finally {
                ArrayPool<uint>.Shared.Return(queue);
            }
        }

        /// <summary>
        /// Rents a queue of double the current length, copies the first <paramref name="count"/> pending elements
        /// across, and returns the old queue to the pool.
        /// </summary>
        static uint[] ExpandQueue(uint[] queue, int count)
        {
            var expanded = ArrayPool<uint>.Shared.Rent(queue.Length * 2);
            Array.Copy(queue, 0, expanded, 0, count);
            ArrayPool<uint>.Shared.Return(queue);
            return expanded;
        }

        /// <summary>
        /// Generates a random layer level using the exponential distribution, clamped to the valid range.
        /// </summary>
        int GetRandomLevel()
        {
            var sample = int.CreateTruncating(_distribution.Sample());
            return Math.Min(sample, maxLayers - 1);
        }
    }
}
