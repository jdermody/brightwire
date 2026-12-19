using System;
using System.Collections.Generic;
using System.Linq;
using BrightData.LinearAlgebra.VectorIndexing;

namespace BrightData.LinearAlgebra.Clustering
{
    /// <summary>
    /// K Means Clustering
    /// </summary>
    /// <param name="context"></param>
    /// <param name="maxIterations"></param>
    internal class KMeans(BrightDataContext context, uint maxIterations = 1000) : IClusteringStrategy
    {
        /// <summary>
        /// Maximum number of samples tried when picking each subsequent k-means++ centroid, guarding
        /// the rejection loop against a degenerate distribution that repeatedly returns chosen vectors.
        /// </summary>
        const int MaxSeedingAttempts = 32;

        public uint[][] Cluster(IReadOnlyVector<float>[] vectors, uint numClusters, DistanceMetric metric)
        {
            // Guard degenerate inputs: there is nothing to cluster, or no clusters were requested.
            if (vectors.Length == 0 || numClusters == 0)
                return [];

            // It is impossible to have more clusters than data points; clamp so the seeding loop and the
            // centroid arrays stay consistent instead of leaving unfilled (null) slots behind.
            numClusters = numClusters > (uint)vectors.Length ? (uint)vectors.Length : numClusters;
            var count = vectors.Length;

            // ---- k-means++ seeding ----
            // https://normaldeviate.wordpress.com/2012-09-30/the-remarkable-k-means/
            // The first centroid is chosen at random; each subsequent centroid is chosen with probability
            // proportional to the squared distance to the nearest already-chosen centroid. Maintaining the
            // minimum distance (rather than the distance to the last centroid) is what spreads the initial
            // centroids apart, and weighting only un-chosen vectors avoids the resampling loops that
            // duplicate data would otherwise cause.
            var chosenMask = new bool[count];
            var minDistanceSquared = new float[count];
            for (var i = 0; i < count; i++)
                minDistanceSquared[i] = float.MaxValue;
            var centroidIndices = new List<uint>((int)numClusters);

            void AddCentroid(uint index)
            {
                if (chosenMask[index])
                    return;
                chosenMask[index] = true;
                centroidIndices.Add(index);
                var centroid = vectors[index];
                for (var i = 0; i < count; i++) {
                    if (i == (int)index) {
                        minDistanceSquared[i] = 0f;
                        continue;
                    }
                    var distance = vectors[i].FindDistance(centroid, metric);
                    var distanceSquared = distance * distance;
                    if (distanceSquared < minDistanceSquared[i])
                        minDistanceSquared[i] = distanceSquared;
                }
            }

            // pick the first cluster at random
            AddCentroid(context.RandomIndex(count));

            for (uint c = 1; c < numClusters; c++) {
                // weight the not-yet-chosen vectors by their squared distance to the nearest chosen centroid
                var weights = new float[count];
                var total = 0f;
                for (var i = 0; i < count; i++) {
                    if (chosenMask[i])
                        continue;
                    weights[i] = minDistanceSquared[i];
                    total += weights[i];
                }

                // If every remaining vector coincides with an already-chosen centroid (e.g. duplicate data)
                // there is no meaningful next centroid to pick; stop seeding early rather than throwing.
                if (total <= 0f)
                    break;

                var distribution = context.CreateCategoricalDistribution(weights);
                // The weights above give zero weight to every chosen vector, so a valid sample is
                // expected immediately; bound the retries so a degenerate sampler cannot spin here.
                uint nextIndex = uint.MaxValue;
                for (var attempt = 0; attempt < MaxSeedingAttempts && nextIndex == uint.MaxValue; attempt++) {
                    var candidate = distribution.Sample();
                    if (!chosenMask[candidate])
                        nextIndex = candidate;
                }
                if (nextIndex == uint.MaxValue)
                    break;
                AddCentroid(nextIndex);
            }

            // ---- initial centroid state ----
            var centroidCount = centroidIndices.Count;
            var centroids = new uint[centroidCount][];
            var centroidVectors = new IReadOnlyVector<float>[centroidCount];
            for (var c = 0; c < centroidCount; c++) {
                centroids[c] = [centroidIndices[c]];
                centroidVectors[c] = vectors[centroidIndices[c]];
            }

            // ---- assign vectors to their nearest centroid and refine until the assignments stabilise ----
            using var vectorSet = VectorSet<float>.CreateFlat(vectors[0].Size, metric);
            vectorSet.Add(vectors);

            for (uint i = 0; i < maxIterations; i++) {
                if (!AssignAndRefine(vectors, vectorSet, centroids, centroidVectors, metric))
                    break;
            }

            return centroids;
        }

        /// <summary>
        /// Assigns every vector to its nearest centroid and recomputes each centroid as the mean of the
        /// vectors assigned to it. Returns true if any assignment changed (i.e. the algorithm has not yet
        /// converged), false otherwise.
        /// </summary>
        static bool AssignAndRefine(
            IReadOnlyVector<float>[] vectors,
            VectorSet<float> vectorSet,
            uint[][] centroids,
            IReadOnlyVector<float>[] centroidVectors,
            DistanceMetric metric)
        {
            // The centroids form the searched set and the data vectors are the queries, so Closest
            // reports for each data vector the index of the centroid nearest to it. The centroid set
            // is rebuilt each iteration because centroids are refined in place.
            using var centroidSet = VectorSet<float>.CreateFlat(vectors[0].Size, metric);
            centroidSet.Add(centroidVectors);

            // closest[v] is the index of the centroid nearest to vector v
            var closest = centroidSet.Closest(vectors);

            // Bucket the vectors by their nearest centroid. Indexing the buckets by centroid id (rather than
            // grouping, which orders groups by first occurrence) keeps centroid i aligned with the vectors
            // actually assigned to it, and represents empty clusters as empty arrays instead of null.
            var buckets = new List<uint>[centroidVectors.Length];
            for (var v = 0; v < closest.Length; v++) {
                var centroidIndex = closest[v];
                (buckets[centroidIndex] ??= []).Add((uint)v);
            }

            var differenceCount = 0;
            for (var i = 0; i < centroidVectors.Length; i++) {
                var members = buckets[i]?.ToArray() ?? [];
                var previous = centroids[i];
                if (previous.Length == members.Length && new HashSet<uint>(previous).SetEquals(members))
                    continue;

                differenceCount++;
                if (members.Length > 0)
                    centroidVectors[i] = vectorSet.GetAverage(members).ToReadOnlyVector();
                // An empty cluster keeps its previous centroid vector rather than being nulled out, so the
                // next iteration can still attract vectors to it and the result never contains a null entry.
                centroids[i] = members;
            }

            return differenceCount > 0;
        }
    }
}