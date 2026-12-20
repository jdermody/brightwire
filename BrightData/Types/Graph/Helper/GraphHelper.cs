using System;
using System.Collections.Generic;

namespace BrightData.Types.Graph.Helper
{
    internal static class GraphHelper<GT>
        where GT : struct, IReadOnlyGraph
    {
        public static IEnumerable<uint> DepthFirstSearch(ref GT graph, uint startNode, Func<uint, bool>? shouldVisit = null, uint indexUpperBound = 0)
        {
            var stack = new Stack<uint>();
            stack.Push(startNode);
            return Search(ref graph, shouldVisit, stack, s => s.Count, (s, n) => s.Push(n), indexUpperBound);
        }

        public static IEnumerable<uint> BreadthFirstSearch(ref GT graph, uint startNode, Func<uint, bool>? shouldVisit = null, uint indexUpperBound = 0)
        {
            var queue = new Queue<uint>();
            queue.Enqueue(startNode);
            return Search(ref graph, shouldVisit, queue, q => q.Count, (q, n) => q.Enqueue(n), indexUpperBound);
        }

        static uint[] Search<TCollection>(
            ref GT graph,
            Func<uint, bool>? shouldVisit,
            TCollection collection,
            Func<TCollection, int> getCount,
            Action<TCollection, uint> enqueue,
            uint indexUpperBound)
        {
            // Visited tracking is indexed by node index. Positionally-indexed graphs have dense indices in
            // [0, Size), but index-keyed graphs (e.g. FixedSizeWeightedGraph) may hold sparse indices, so
            // callers can pass indexUpperBound (the maximum node index + 1) to size the visited array safely.
            // It falls back to the node count when not supplied.
            var visitedLength = indexUpperBound > 0 ? (int)indexUpperBound : (int)graph.Size;
            var ret = new uint[graph.Size];
            var visited = new bool[visitedLength];
            var count = 0;

            // Initial node already enqueued by caller
            while (getCount(collection) > 0)
            {
                var node = GetNextNode(collection);
                // Skip indices outside the visited range (e.g. a dangling neighbour reference) instead of throwing
                if (node < (uint)visitedLength && !visited[node] && (shouldVisit?.Invoke(node) ?? true))
                {
                    visited[node] = true;
                    ret[count++] = node;
                    foreach (var successor in graph.GetConnectedNodes(node))
                        if (successor < (uint)visitedLength && !visited[successor])
                            enqueue(collection, successor);
                }
            }

            return ret[..count];
        }

        static uint GetNextNode<TCollection>(TCollection collection)
        {
            if (collection is Stack<uint> stack)
                return stack.Pop();
            if (collection is Queue<uint> queue)
                return queue.Dequeue();
            throw new ArgumentException("Collection must be Stack<uint> or Queue<uint>");
        }
    }
}
