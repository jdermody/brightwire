using System;
using System.Buffers;
using System.Numerics;

namespace BrightData.Types.Helper
{
    internal static class WeightedGraphHelper
    {
        /// <summary>
        /// Returns the neighbour indices of the node with the specified index
        /// </summary>
        /// <param name="nodeIndex">Index of the node whose neighbours are required</param>
        /// <returns>Span of neighbour indices</returns>
        public delegate ReadOnlySpan<uint> GetNeighboursDelegate(uint nodeIndex);

        /// <summary>
        /// Performs a best-first (probabilistic) search from an entry point towards a query node,
        /// returning the closest nodes found in a fixed size sorted array.
        /// </summary>
        /// <typeparam name="W">Type of weight (distance)</typeparam>
        /// <typeparam name="RAT">Return array type - receives the closest nodes found</typeparam>
        /// <typeparam name="CAT">Candidate array type - the search frontier</typeparam>
        /// <param name="q">Node index to query</param>
        /// <param name="entryPoint">Node index from which to start the search</param>
        /// <param name="size">Upper bound (exclusive) on the node indices used by the search; node
        /// indices are expected to be in the range [0, size) and indices outside it are ignored</param>
        /// <param name="distanceCalculator">Weight calculator</param>
        /// <param name="getNeighbours">Returns the neighbours of a node</param>
        /// <returns>Fixed size sorted array of the closest nodes found and their distances to the query</returns>
        /// <remarks>
        /// Weights are always measured from a node towards the query, i.e. via
        /// <c>GetWeight(node, q)</c>. The search prunes candidates once the best unexpanded candidate
        /// is farther from the query than the worst node stored in a full result set (the standard
        /// k-NN cutoff). Because the graph is only used for traversal while weights are direct
        /// distances to the query, the graph need not be metric-consistent - a node that is far from
        /// the query may still neighbour a node that is close to it - so results are approximate.
        /// Visited nodes are tracked with a pooled flag array (rented per call and returned once the
        /// search completes) instead of a hash set, to avoid per-search allocations; neighbour indices
        /// outside [0, size) are ignored.
        /// </remarks>
        public static RAT SearchFixedSize<W, RAT, CAT>(uint q, uint entryPoint, uint size, ICalculateNodeWeights<W> distanceCalculator, GetNeighboursDelegate getNeighbours)
            where W : unmanaged, INumber<W>, IMinMaxValue<W>
            where RAT : struct, IFixedSizeSortedArray<uint, W>
            where CAT : struct, IFixedSizeSortedArray<uint, W>
        {
            var visitedLength = (int)size;
            var visited = ArrayPool<bool>.Shared.Rent(visitedLength);
            try {
                Array.Clear(visited, 0, visitedLength);
                // tolerate an entry point outside the valid range, matching the previous hash-set-based behaviour
                if (entryPoint < size)
                    visited[entryPoint] = true;

                var candidates = new CAT();
                var distanceEQ = distanceCalculator.GetWeight(entryPoint, q);
                candidates.TryAdd(entryPoint, distanceEQ);
                var ret = new RAT();
                ret.TryAdd(entryPoint, distanceEQ);

                while (candidates.Size > 0) {
                    var c = candidates.RemoveAt(0);
                    var distanceC = distanceCalculator.GetWeight(c, q);

                    // k-NN cutoff: once the result set is full, the best candidate that is worse than
                    // the worst stored distance can be rejected. While the set is incomplete this can
                    // never trigger anyway - while incomplete, MaxWeight is the entry point's distance
                    // and every candidate was admitted with a strictly smaller distance
                    if (ret.Size == ret.MaxSize && distanceC > ret.MaxWeight)
                        break;

                    foreach (var neighbour in getNeighbours(c)) {
                        if (neighbour >= size || visited[neighbour])
                            continue;
                        visited[neighbour] = true;

                        // only nodes strictly closer than the worst distance found so far can
                        // improve the result set; MaxWeight is the stored weight of the worst node
                        if ((distanceEQ = distanceCalculator.GetWeight(neighbour, q)) < ret.MaxWeight) {
                            candidates.TryAdd(neighbour, distanceEQ);
                            ret.TryAdd(neighbour, distanceEQ);
                        }
                    }
                }
                return ret;
            }
            finally {
                ArrayPool<bool>.Shared.Return(visited);
            }
        }
    }
}
