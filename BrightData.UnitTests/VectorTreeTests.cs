using System;
using System.Collections.Generic;
using System.Linq;
using BrightData.Helper.Vectors;
using BrightData.LinearAlgebra.VectorIndexing;
using BrightData.Types;
using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    /// <summary>
    /// Correctness tests for the KD tree and ball tree vector search structures. These tests
    /// verify tree invariants and equivalence with brute-force k-nearest-neighbour search over
    /// non-degenerate data (random, clustered, duplicate-heavy and sorted). The older
    /// TestKDTree/TestBallTree tests in VectorSetTests only query with the stored vectors
    /// themselves, which cannot detect incorrect splits or unsound pruning.
    /// </summary>
    public class VectorTreeTests : UnitTestBase
    {
        static IStoreVectors<float> CreateRandomVectorStore(uint count, uint dimension, int seed)
        {
            var vectors = VectorSet<float>.GetStorage(VectorStorageType.InMemory, dimension, count);
            var random = new Random(seed);
            for (var i = 0U; i < count; i++)
            {
                var vector = new float[dimension];
                for (var d = 0U; d < dimension; d++)
                    vector[d] = (float)random.NextDouble() * 100f;
                vectors.Add(vector);
            }
            return vectors;
        }

        static (uint Index, float Distance)[] BruteForceKnn(IReadOnlyVectorStore<float> vectors, uint count, ReadOnlySpan<float> query, DistanceMetric metric, int k)
        {
            var all = new List<(uint Index, float Distance)>((int)count);
            for (var i = 0U; i < count; i++)
                all.Add((i, vectors[i].FindDistance(query, metric)));
            all.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            return all.Take(k).ToArray();
        }

        [Fact]
        public void TestKDTreeSplitInvariant()
        {
            const uint count = 500;
            const uint dimension = 4;
            using var vectors = CreateRandomVectorStore(count, dimension, seed: 12345);
            var tree = new VectorKDTree<float>(vectors);

            // Every vector must appear in the tree exactly once
            var allIndices = tree.GetAllVectorIndices(tree.RootNodeIndex).OrderBy(x => x).ToArray();
            allIndices.Should().HaveCount((int)count);
            for (var i = 0; i < (int)count; i++)
                allIndices[i].Should().Be((uint)i);

            // Each node must partition the vectors of its child subtrees around itself on the
            // split axis (depth % dimension): left subtree values <= node value <= right subtree
            var violations = 0;
            void CheckNode(uint nodeIndex, int depth)
            {
                var node = tree.GetNodeByIndex(nodeIndex);
                var axis = depth % (int)dimension;
                var nodeValue = vectors[node.VectorIndex][axis];
                if (node.HasLeftBranch)
                {
                    foreach (var vectorIndex in tree.GetAllVectorIndices(node.LeftNodeIndex!.Value))
                        if (vectors[vectorIndex][axis] > nodeValue)
                            violations++;
                    CheckNode(node.LeftNodeIndex!.Value, depth + 1);
                }
                if (node.HasRightBranch)
                {
                    foreach (var vectorIndex in tree.GetAllVectorIndices(node.RightNodeIndex!.Value))
                        if (vectors[vectorIndex][axis] < nodeValue)
                            violations++;
                    CheckNode(node.RightNodeIndex!.Value, depth + 1);
                }
            }
            CheckNode(tree.RootNodeIndex, 0);

            violations.Should().Be(0, "every node must partition its child subtrees around its median on the split axis");
            tree.TreeDepth.Should().BeLessThanOrEqualTo((int)Math.Ceiling(Math.Log2(count)) + 2, "median splits keep the tree balanced");
        }

        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        [InlineData(8)]
        public void TestKDTreeMatchesBruteForce(int k)
        {
            const uint count = 400;
            const uint dimension = 4;
            using var vectors = CreateRandomVectorStore(count, dimension, seed: 999);
            var tree = new VectorKDTree<float>(vectors);
            var random = new Random(777);
            var query = new float[dimension];

            for (var trial = 0; trial < 100; trial++)
            {
                for (var d = 0; d < dimension; d++)
                    query[d] = (float)random.NextDouble() * 100f;

                var expected = BruteForceKnn(vectors, count, query, DistanceMetric.Euclidean, k);
                var results = tree.KnnSearch<FixedSizeSortedAscending8Array<uint, float>>(query);

                results.Size.Should().Be((byte)8);

                // Compare index membership (order independent - tied distances can order
                // differently) followed by the ascending weight sequences
                var actual = results.Elements.Take(k).ToArray();
                actual.Select(x => x.Value).Should().BeEquivalentTo(expected.Select(x => x.Index), $"trial {trial}");
                for (var i = 0; i < k; i++)
                    actual[i].Weight.Should().BeApproximately(expected[i].Distance, 1e-3f, $"rank {i} distance of trial {trial}");

                var search = tree.Search(query);
                search.Distance.Should().BeApproximately(expected[0].Distance, 1e-3f, $"best distance of trial {trial}");
            }
        }

        [Fact]
        public void TestKDTreeHandlesDuplicateVectors()
        {
            // Massive duplicates stress the three-way partitioning: it must still place a
            // valid median and return optimal-distance results despite the ties
            var vectors = VectorSet<float>.GetStorage(VectorStorageType.InMemory, 3, 200);
            for (var i = 0; i < 200; i++)
                vectors.Add((i % 3) switch
                {
                    0 => new float[] { 1f, 1f, 1f },
                    1 => new float[] { 2f, 2f, 2f },
                    _ => new float[] { 3f, 3f, 3f }
                });

            var tree = new VectorKDTree<float>(vectors);

            // All 200 vectors must be present exactly once
            var allIndices = tree.GetAllVectorIndices(tree.RootNodeIndex).ToArray();
            allIndices.Should().HaveCount(200);
            allIndices.Distinct().Count().Should().Be(200);

            // Distinct distances to the query: sqrt(0.75) to the (2,2,2) and (3,3,3) groups and
            // sqrt(6.75) to the (1,1,1) group. With 133 tied candidates the specific ranks are
            // arbitrary, but every returned result must have an optimal distance.
            var optimalDistance = MathF.Sqrt(0.75f);
            var query = new float[] { 2.5f, 2.5f, 2.5f };
            var results = tree.KnnSearch<FixedSizeSortedAscending8Array<uint, float>>(query);
            results.Size.Should().Be(8);
            foreach (var element in results.Elements)
                element.Weight.Should().BeApproximately(optimalDistance, 1e-4f);

            var search = tree.Search(query);
            search.Distance.Should().BeApproximately(optimalDistance, 1e-4f);
        }

        [Fact]
        public void TestKDTreeHandlesIdenticalVectors()
        {
            // Every vector identical: the partition must still produce a balanced tree
            // containing every vector exactly once, and a zero-distance best match
            var vectors = VectorSet<float>.GetStorage(VectorStorageType.InMemory, 3, 50);
            for (var i = 0; i < 50; i++)
                vectors.Add([1f, 2f, 3f]);

            var tree = new VectorKDTree<float>(vectors);
            var allIndices = tree.GetAllVectorIndices(tree.RootNodeIndex).ToArray();
            allIndices.Should().HaveCount(50);
            allIndices.Distinct().Count().Should().Be(50);

            var query = new float[] { 1f, 2f, 3f };
            var search = tree.Search(query);
            search.Distance.Should().Be(0f);
            search.BestVectorIndex.Should().BeInRange(0U, 49U);

            var results = tree.KnnSearch<FixedSizeSortedAscending8Array<uint, float>>(query);
            results.Size.Should().Be(8);
            foreach (var element in results.Elements)
            {
                element.Weight.Should().Be(0f);
                element.Value.Should().BeInRange(0U, 49U);
            }
        }

        [Fact]
        public void TestKDTreeHandlesSortedInput()
        {
            // Sorted input on the root split axis is the classic worst case for pivot
            // selection - median-of-three pivoting must keep this both fast and correct
            const uint count = 300;
            var vectors = VectorSet<float>.GetStorage(VectorStorageType.InMemory, 2, count);
            var random = new Random(8);
            for (var i = 0; i < (int)count; i++)
                vectors.Add([(float)i, (float)random.NextDouble()]);

            var tree = new VectorKDTree<float>(vectors);
            tree.TreeDepth.Should().BeLessThanOrEqualTo((int)Math.Ceiling(Math.Log2(count)) + 2);

            var query = new float[] { (float)random.NextDouble() * count, (float)random.NextDouble() };
            var expected = BruteForceKnn(vectors, count, query, DistanceMetric.Euclidean, 5);
            var results = tree.KnnSearch<FixedSizeSortedAscending8Array<uint, float>>(query);
            var actual = results.Elements.Take(5).ToArray();

            actual.Select(x => x.Value).Should().BeEquivalentTo(expected.Select(x => x.Index));
            for (var i = 0; i < 5; i++)
                actual[i].Weight.Should().BeApproximately(expected[i].Distance, 1e-3f);
        }

        [Theory]
        [InlineData(DistanceMetric.Euclidean)]
        [InlineData(DistanceMetric.Manhattan)]
        [InlineData(DistanceMetric.Angular)]
        public void TestBallTreeMatchesBruteForce(DistanceMetric metric)
        {
            const uint count = 400;
            const uint dimension = 4;
            using var vectors = CreateRandomVectorStore(count, dimension, seed: 555);
            var tree = new VectorBallTree<float>(vectors, metric);
            var random = new Random(333);
            var query = new float[dimension];

            for (var trial = 0; trial < 100; trial++)
            {
                for (var d = 0; d < dimension; d++)
                    query[d] = (float)random.NextDouble() * 100f;

                // Compare the entire result set (not just the top few) so that unsound
                // pruning against a partial result set cannot slip through unnoticed
                var expected = BruteForceKnn(vectors, count, query, metric, 8);
                var results = tree.KnnSearch<FixedSizeSortedAscending8Array<uint, float>>(query);

                results.Size.Should().Be(8);
                var actual = results.Elements.ToArray();
                actual.Select(x => x.Value).Should().BeEquivalentTo(expected.Select(x => x.Index), $"trial {trial} with {metric}");
                for (var i = 0; i < 8; i++)
                    actual[i].Weight.Should().BeApproximately(expected[i].Distance, 1e-3f, $"rank {i} distance of trial {trial} with {metric}");

                var search = tree.Search(query);
                search.Distance.Should().BeApproximately(expected[0].Distance, 1e-3f, $"best distance of trial {trial} with {metric}");
            }
        }

        [Fact]
        public void TestBallTreeMatchesBruteForceOnClusteredData()
        {
            // Clustered data produces tight balls, which exercises the pruning path much
            // harder than uniform random data
            const uint count = 400;
            const uint dimension = 4;
            float[][] centers =
            [
                [0f, 0f, 0f, 0f],
                [60f, 60f, 60f, 60f],
                [0f, 60f, 0f, 60f],
                [60f, 0f, 60f, 0f],
            ];
            var vectors = VectorSet<float>.GetStorage(VectorStorageType.InMemory, dimension, count);
            var random = new Random(2024);
            for (var i = 0U; i < count; i++)
            {
                var center = centers[(int)(i % (uint)centers.Length)];
                var vector = new float[dimension];
                for (var d = 0; d < dimension; d++)
                    vector[d] = center[d] + (float)(random.NextDouble() - 0.5) * 4f;
                vectors.Add(vector);
            }

            var tree = new VectorBallTree<float>(vectors, DistanceMetric.Euclidean);
            for (var trial = 0; trial < 50; trial++)
            {
                var center = centers[random.Next(centers.Length)];
                var query = new float[dimension];
                for (var d = 0; d < dimension; d++)
                    query[d] = center[d] + (float)(random.NextDouble() - 0.5) * 10f;

                var expected = BruteForceKnn(vectors, count, query, DistanceMetric.Euclidean, 8);
                var results = tree.KnnSearch<FixedSizeSortedAscending8Array<uint, float>>(query);

                results.Size.Should().Be(8);
                var actual = results.Elements.ToArray();
                actual.Select(x => x.Value).Should().BeEquivalentTo(expected.Select(x => x.Index), $"trial {trial}");
                for (var i = 0; i < 8; i++)
                    actual[i].Weight.Should().BeApproximately(expected[i].Distance, 1e-3f, $"rank {i} distance of trial {trial}");
            }
        }

        [Theory]
        [InlineData(DistanceMetric.Cosine)]
        [InlineData(DistanceMetric.MeanSquared)]
        [InlineData(DistanceMetric.SquaredEuclidean)]
        [InlineData(DistanceMetric.InnerProductSpace)]
        public void TestBallTreeRejectsNonMetricDistances(DistanceMetric metric)
        {
            // These distances do not satisfy the triangle inequality, so ball pruning would
            // silently return wrong results - the tree must reject them up front instead
            using var vectors = CreateRandomVectorStore(10, 4, seed: 1);
            Assert.Throws<NotSupportedException>(() => new VectorBallTree<float>(vectors, metric));
        }

        [Fact]
        public void TestBallTreeBallInvariants()
        {
            const uint count = 300;
            const uint dimension = 4;
            using var vectors = CreateRandomVectorStore(count, dimension, seed: 4242);
            var tree = new VectorBallTree<float>(vectors, DistanceMetric.Euclidean);

            void CheckNode(uint nodeIndex)
            {
                var node = tree.GetNodeByIndex(nodeIndex);
                if (node.HasLeftBranch || node.HasRightBranch)
                {
                    // Internal nodes carry ball data covering their whole subtree
                    node.Centroid.Length.Should().Be((int)dimension);
                    foreach (var vectorIndex in tree.KDTree.GetAllVectorIndices(nodeIndex))
                    {
                        var distance = vectors[vectorIndex].FindDistance(node.Centroid, DistanceMetric.Euclidean);
                        distance.Should().BeLessThanOrEqualTo(node.Radius + 1e-3f,
                            $"vector {vectorIndex} lies outside the ball of node {nodeIndex}");
                    }
                }
                else
                {
                    // Leaves carry no ball data
                    node.Centroid.IsEmpty.Should().BeTrue($"leaf node {nodeIndex} should not have ball data");
                    node.Radius.Should().Be(0f);
                }
                if (node.HasLeftBranch) CheckNode(node.LeftNodeIndex!.Value);
                if (node.HasRightBranch) CheckNode(node.RightNodeIndex!.Value);
            }
            CheckNode(tree.RootNodeIndex);
        }

        [Fact]
        public void TestTreeRequiresNonEmptyStore()
        {
            using var vectors = VectorSet<float>.GetStorage(VectorStorageType.InMemory, 3, null);
            Assert.Throws<ArgumentException>(() => new VectorKDTree<float>(vectors));
        }
    }
}
