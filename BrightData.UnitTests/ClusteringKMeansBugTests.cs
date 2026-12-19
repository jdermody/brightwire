using System;
using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    /// <summary>
    /// Tests that demonstrate the KMeans clustering defects identified during review.
    /// Each test asserts the correct (desired) behaviour and therefore FAILS against the
    /// current implementation; they are expected to pass once KMeans is fixed. The comment
    /// above each test identifies the specific defect it highlights.
    /// </summary>
    public class ClusteringKMeansBugTests : UnitTestBase
    {
        IReadOnlyVector<float> V(params float[] values) => _context.CreateReadOnlyVector(values);

        /// <summary>
        /// Runs the clusterer, capturing any exception so the test can assert on the failure
        /// rather than blowing up with an unhandled exception.
        /// </summary>
        static uint[][]? Run(IClusteringStrategy clusterer, IReadOnlyVector<float>[] vectors, uint numClusters, out Exception? error)
        {
            error = null;
            try {
                return clusterer.Cluster(vectors, numClusters, DistanceMetric.Euclidean);
            } catch (Exception ex) {
                error = ex;
                return null;
            }
        }

        // DEFECT (numClusters not validated against input size): when numClusters > vectors.Length the
        // k-means++ seeding loop stops at vectors.Length, leaving trailing null entries in centroidVectors.
        // Closest() then dereferences a null vector and throws NullReferenceException.
        [Fact]
        public void MoreClustersThanVectors_ShouldNotThrow()
        {
            var clusterer = _context.NewKMeansClustering();
            var vectors = new IReadOnlyVector<float>[] {
                V(0f, 0f, 0f), V(1f, 0f, 0f), V(0f, 1f, 0f)
            };

            var clusters = Run(clusterer, vectors, 5, out var error);

            error.Should().BeNull("clustering with more clusters than vectors must not throw a NullReferenceException");
            clusters!.ShouldBeValidPartition(vectors.Length);
        }

        // DEFECT (empty input not handled): RandomIndex(0) / vectors.First() throw on an empty input
        // instead of returning an empty result.
        [Fact]
        public void EmptyInput_ShouldReturnEmpty()
        {
            var clusterer = _context.NewKMeansClustering();

            var clusters = Run(clusterer, [], 2, out var error);

            error.Should().BeNull("clustering an empty input must not throw");
            clusters.Should().BeEmpty();
        }

        // DEFECT (numClusters == 0 not handled): the unconditional first AddCluster writes to
        // centroids[0] on a zero-length array, throwing IndexOutOfRangeException.
        [Fact]
        public void ZeroClusters_ShouldReturnEmpty()
        {
            var clusterer = _context.NewKMeansClustering();
            var vectors = new IReadOnlyVector<float>[] { V(0f, 0f, 0f), V(1f, 1f, 1f) };

            var clusters = Run(clusterer, vectors, 0, out var error);

            error.Should().BeNull("clustering with zero clusters must not throw");
            clusters.Should().BeEmpty();
        }

        // DEFECT (seeding not robust to duplicate data): identical vectors make every seeding distance
        // zero, so the categorical distribution throws ArgumentException ("values must sum to a positive,
        // finite total") instead of clustering gracefully.
        [Fact]
        public void IdenticalVectors_ShouldNotThrow()
        {
            var clusterer = _context.NewKMeansClustering();
            var vectors = new IReadOnlyVector<float>[] {
                V(0f, 0f, 0f), V(0f, 0f, 0f), V(0f, 0f, 0f)
            };

            var clusters = Run(clusterer, vectors, 2, out var error);

            error.Should().BeNull("clustering identical vectors must not throw an ArgumentException from the seeding distribution");
            clusters!.ShouldBeValidPartition(vectors.Length);
        }

        // DEFECT (HIGH - empty cluster handling / GroupBy ordering): when a centroid ends up with no
        // members the regrouping loop leaves a null entry in the result, and dereferencing that null on a
        // later iteration throws NullReferenceException. Deterministic repro: this dataset with random
        // seed 37 produces a NullReferenceException in the current implementation.
        [Fact]
        public void EmptyCluster_ShouldNotProduceNullsOrThrow()
        {
            var context = new BrightDataContext(null, 37);
            var clusterer = context.NewKMeansClustering();
            var vectors = new IReadOnlyVector<float>[] {
                V(0f, 0f), V(.1f, 0f), V(0f, .1f), V(.1f, .1f), V(0f, 0f),
                V(5f, 0f),
                V(0f, 5f), V(0f, 5.1f)
            };

            var clusters = Run(clusterer, vectors, 3, out var error);

            error.Should().BeNull("clustering must not throw a NullReferenceException when a cluster becomes empty");
            clusters!.ShouldBeValidPartition(vectors.Length);
        }
    }
}