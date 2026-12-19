using System.Collections.Generic;
using System.Linq;

namespace BrightData.LinearAlgebra.Clustering
{
    /// <summary>
    /// Hierarchical (agglomerative) clustering using centroid linkage: the closest pair of clusters is
    /// repeatedly merged, where a cluster's position is the mean (centroid) of its members. Because clusters
    /// are compared by their centroids, the merge order is not guaranteed to be monotonic (dendrogram
    /// inversions are possible), and ties are broken by node order.
    /// </summary>
    /// <remarks>
    /// Pairwise centroid distances are cached so that merging only recomputes the merged node's distances
    /// (O(n) per merge). This keeps the expensive distance calculations at O(n^2) overall, rather than the
    /// O(n^3) of rescanning every pair on every merge. The trade-off is an O(n^2) distance matrix.
    /// </remarks>
    internal class Hierarchical : IClusteringStrategy
    {
        public uint[][] Cluster(IReadOnlyVector<float>[] vectors, uint numClusters, DistanceMetric metric)
        {
            // Guard degenerate inputs: there is nothing to cluster, or no clusters were requested.
            if (vectors.Length == 0 || numClusters == 0)
                return [];

            var count = vectors.Length;

            // More clusters than data points: every vector is its own cluster. Short-circuit to avoid
            // building a distance matrix that the (non-running) merge loop would never use.
            if (numClusters >= count)
                return [.. vectors.Select((_, i) => new uint[] { (uint)i })];

            // Current state: each active node has a centroid vector (the mean of its members) and the list of
            // member indices. Merged-away nodes are marked inactive rather than removed from the array.
            var centroids = new IReadOnlyVector<float>[count];
            var members = new List<uint>[count];
            var active = new bool[count];
            for (var i = 0; i < count; i++) {
                centroids[i] = vectors[i];
                members[i] = [(uint)i];
                active[i] = true;
            }

            // Cache the pairwise distances between centroids.
            var distances = new float[count, count];
            for (var i = 0; i < count; i++)
                for (var j = i + 1; j < count; j++)
                    distances[i, j] = distances[j, i] = vectors[i].FindDistance(vectors[j], metric);

            // Track the node count manually rather than re-counting the active set on every iteration.
            var nodeCount = count;
            while (nodeCount > numClusters) {
                // Find the closest pair of active nodes using the cached matrix (cheap array lookups).
                var bestLeft = -1;
                var bestRight = -1;
                var bestDistance = float.MaxValue;
                for (var i = 0; i < count; i++) {
                    if (!active[i])
                        continue;
                    for (var j = i + 1; j < count; j++) {
                        if (!active[j])
                            continue;
                        if (distances[i, j] < bestDistance) {
                            bestDistance = distances[i, j];
                            bestLeft = i;
                            bestRight = j;
                        }
                    }
                }

                // Defensive: no active pairs remain (should not happen while nodeCount > numClusters >= 1).
                if (bestLeft < 0)
                    break;

                // Merge bestRight into bestLeft. The new centroid is the weighted average of the two centroids,
                // matching the centroid-linkage used when nodes were merged previously.
                var mergedCount = members[bestLeft].Count + members[bestRight].Count;
                centroids[bestLeft] = centroids[bestLeft]
                    .Multiply(members[bestLeft].Count)
                    .Add(centroids[bestRight].Multiply(members[bestRight].Count))
                    .Multiply(1f / mergedCount);
                members[bestLeft].AddRange(members[bestRight]);
                members[bestRight] = [];
                active[bestRight] = false;
                nodeCount--;

                // Recompute only the merged centroid's distances to the other active nodes.
                for (var j = 0; j < count; j++) {
                    if (j == bestLeft || !active[j])
                        continue;
                    distances[bestLeft, j] = distances[j, bestLeft] = centroids[bestLeft].FindDistance(centroids[j], metric);
                }
            }

            return [.. Enumerable.Range(0, count).Where(i => active[i]).Select(i => members[i].ToArray())];
        }
    }
}