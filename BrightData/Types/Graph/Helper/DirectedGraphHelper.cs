using System;
using System.Collections.Generic;

namespace BrightData.Types.Graph.Helper
{
    internal static class DirectedGraphHelper<GT>
        where GT: struct, IReadOnlyDirectedGraph
    {
        public static IEnumerable<uint> TopologicalSort(ref GT graph)
        {
            var size = graph.Size;
            // Compute in-degrees by enumerating each node's successors through GetConnectedNodes so the
            // initial counts stay consistent with the per-successor decrements below. Seeding from
            // GetInDegree instead would be wrong for graphs that permit parallel edges (e.g.
            // MultiDirectedGraph): GetInDegree counts every edge while GetConnectedNodes yields each unique
            // successor once, so a node reached by several parallel edges would never have its in-degree
            // driven to zero and would be misreported as part of a cycle.
            var inDegree = new uint[size];
            for (var i = 0U; i < size; i++)
                foreach (var successor in graph.GetConnectedNodes(i))
                    if (successor < size)
                        inDegree[successor]++;

            var queue = new Queue<uint>();
            for (var i = 0U; i < size; i++)
                if (inDegree[i] == 0)
                    queue.Enqueue(i);

            var count = 0U;
            var sorted = new uint[size];
            while (queue.Count > 0) {
                var node = queue.Dequeue();
                sorted[count++] = node;

                foreach (var successor in graph.GetConnectedNodes(node)) {
                    if (successor >= size)
                        continue;
                    inDegree[successor]--;
                    if (inDegree[successor] == 0)
                        queue.Enqueue(successor);
                }
            }

            // If sorted count != node count then there's a cycle
            return count == size 
                ? sorted[..(int)count] 
                : []
            ;
        }
    }
}