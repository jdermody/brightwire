using System.Linq;
using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    public class ClusteringTests : UnitTestBase
    {
        [Fact]
        public void Hierarchical()
        {
            var clusterer = _context.NewHierarchicalClustering();
            var vectors = new IReadOnlyVector<float>[] {
                _context.CreateReadOnlyVector(0f, 0f, 0f),
                _context.CreateReadOnlyVector(0.1f, 0.1f, 0.1f),
                _context.CreateReadOnlyVector(0.8f, 0.8f, 0.8f),
            };
            var clusters = clusterer.Cluster(vectors, 2, DistanceMetric.Euclidean);
            clusters.Length.Should().Be(2);
            clusters[0].Should().BeEquivalentTo([0U, 1U]);
            clusters[1].Should().BeEquivalentTo([2U]);
        }

        [Fact]
        public void KMeans()
        {
            var clusterer = _context.NewKMeansClustering();
            var vectors = new IReadOnlyVector<float>[] {
                _context.CreateReadOnlyVector(0f, 0f, 0f),
                _context.CreateReadOnlyVector(0.1f, 0.1f, 0.1f),
                _context.CreateReadOnlyVector(0.8f, 0.8f, 0.8f),
            };
            var clusters = clusterer.Cluster(vectors, 2, DistanceMetric.Euclidean);
            // Cluster indices are arbitrary (they follow centroid initialisation), so validate the
            // resulting partition rather than asserting a specific ordering of the clusters.
            clusters.Length.Should().Be(2);
            clusters.ShouldBeValidPartition(vectors.Length);
            clusters
                .Select(c => string.Join("-", c.OrderBy(x => x)))
                .Should()
                .BeEquivalentTo(["0-1", "2"]);
        }
    }
}
