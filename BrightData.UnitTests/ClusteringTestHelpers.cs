using System.Linq;
using AwesomeAssertions;

namespace BrightData.UnitTests
{
    /// <summary>
    /// Shared assertions for the clustering strategies.
    /// </summary>
    internal static class ClusteringTestHelpers
    {
        /// <summary>
        /// Asserts that <paramref name="clusters"/> is a valid partition of the vector indices
        /// [0, vectorCount): there are no null entries and every vector appears in exactly one cluster.
        /// </summary>
        /// <param name="clusters">The clustering result to validate.</param>
        /// <param name="vectorCount">How many input vectors were clustered.</param>
        public static void ShouldBeValidPartition(this uint[][] clusters, int vectorCount)
        {
            clusters.Should().NotBeNull("the clustering result should not be null");
            clusters.Count(c => c is null).Should().Be(0, "no cluster entry should be null");

            var all = clusters.Where(c => c is not null).SelectMany(c => c).ToArray();
            all.Length.Should().Be(vectorCount, "every vector should appear in exactly one cluster");
            all.Distinct().Count().Should().Be(vectorCount, "no vector should appear in more than one cluster");
            all.Should().BeEquivalentTo(
                Enumerable.Range(0, vectorCount).Select(x => (uint)x).ToArray(),
                "the clusters should partition all vector indices exactly");
        }
    }
}