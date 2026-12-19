using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    /// <summary>
    /// Edge-case and contract tests for the clustering strategies (review gap coverage).
    /// These assert correct behaviour and should PASS against the current implementation.
    /// </summary>
    public class ClusteringEdgeCaseTests : UnitTestBase
    {
        IReadOnlyVector<float> V(params float[] values) => _context.CreateReadOnlyVector(values);

        // ---- Hierarchical edge cases ----

        [Fact]
        public void Hierarchical_SingleCluster_ContainsAllVectors()
        {
            var clusterer = _context.NewHierarchicalClustering();
            var vectors = new IReadOnlyVector<float>[] { V(0f, 0f, 0f), V(1f, 0f, 0f), V(0f, 1f, 0f) };

            var clusters = clusterer.Cluster(vectors, 1, DistanceMetric.Euclidean);

            clusters.Length.Should().Be(1);
            clusters[0].Should().BeEquivalentTo([0U, 1U, 2U]);
        }

        [Fact]
        public void Hierarchical_MoreClustersThanVectors_ClampsToVectorCount()
        {
            var clusterer = _context.NewHierarchicalClustering();
            var vectors = new IReadOnlyVector<float>[] { V(0f, 0f, 0f), V(1f, 0f, 0f), V(0f, 1f, 0f) };

            var clusters = clusterer.Cluster(vectors, 5, DistanceMetric.Euclidean);

            // Hierarchical can never produce more clusters than it has nodes to merge, so it
            // effectively clamps to the vector count and returns singletons.
            clusters.Length.Should().Be(vectors.Length);
            clusters.ShouldBeValidPartition(vectors.Length);
        }

        [Fact]
        public void Hierarchical_EmptyInput_ReturnsEmpty()
        {
            var clusterer = _context.NewHierarchicalClustering();

            var clusters = clusterer.Cluster([], 2, DistanceMetric.Euclidean);

            clusters.Should().BeEmpty();
        }

        // ---- KMeans happy path (regression guard for the partition invariant) ----

        [Fact]
        public void KMeans_WellSeparatedData_ProducesValidPartition()
        {
            var clusterer = _context.NewKMeansClustering();
            var vectors = new IReadOnlyVector<float>[] {
                V(0f, 0f), V(.1f, 0f), V(0f, .1f),
                V(10f, 10f), V(10.1f, 10f), V(10f, 10.1f)
            };

            var clusters = clusterer.Cluster(vectors, 2, DistanceMetric.Euclidean);

            clusters.ShouldBeValidPartition(vectors.Length);
        }

        // ---- NMF contract (validates the applied NonNegativeMatrixFactorisation fixes) ----

        [Fact]
        public void Nmf_ReturnsExactlyNumClusters()
        {
            var clusterer = _context.NewNNMFClustering(500);
            var vectors = new IReadOnlyVector<float>[] {
                V(0f, 0f), V(.1f, 0f), V(0f, .1f),
                V(10f, 10f), V(10.1f, 10f), V(10f, 10.1f)
            };

            var clusters = clusterer.Cluster(vectors, 2, DistanceMetric.Euclidean);

            // The result is indexed by cluster id, so it always contains exactly numClusters entries.
            clusters.Length.Should().Be(2);
            clusters.ShouldBeValidPartition(vectors.Length);
        }

        [Fact]
        public void Nmf_MoreClustersThanVectors_StillReturnsNumClusters()
        {
            var clusterer = _context.NewNNMFClustering(500);
            var vectors = new IReadOnlyVector<float>[] { V(0f, 0f), V(1f, 0f), V(0f, 1f) };

            var clusters = clusterer.Cluster(vectors, 5, DistanceMetric.Euclidean);

            clusters.Length.Should().Be(5);
            clusters.ShouldBeValidPartition(vectors.Length);
        }

        [Fact]
        public void Nmf_EmptyInput_ReturnsEmpty()
        {
            var clusterer = _context.NewNNMFClustering(500);

            var clusters = clusterer.Cluster([], 2, DistanceMetric.Euclidean);

            clusters.Should().BeEmpty();
        }

        [Fact]
        public void Nmf_ZeroClusters_ReturnsEmpty()
        {
            var clusterer = _context.NewNNMFClustering(500);
            var vectors = new IReadOnlyVector<float>[] { V(0f, 0f), V(1f, 1f) };

            var clusters = clusterer.Cluster(vectors, 0, DistanceMetric.Euclidean);

            clusters.Should().BeEmpty();
        }
    }
}