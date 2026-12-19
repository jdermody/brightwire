using System;
using System.Linq;
using BrightData.LinearAlgebra.VectorIndexing;
using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    public class VectorIndexTests : UnitTestBase
    {
        [Fact]
        public void Average()
        {
            var index = VectorSet<float>.CreateFlat(4);
            index.Add([0, 1, 1, 1]);
            index.Add([0, 0, 0, 0]);
            index.Add([0, -1, -1, -1]);

            var average = index.GetAverage(0, 1, 2);
            average.Should().BeEquivalentTo([0, 0, 0, 0]);
        }

        [Fact]
        public void FlatIndex()
        {
            var index = VectorSet<float>.CreateFlat(4);
            index.Add([0, 1, 1, 1]);
            index.Add([0, 0, 0, 0]);
            index.Add([0, -1, -1, -1]);

            var rank = index.Rank([0, 2, 2, 2]).ToArray();
            rank.First().Should().Be(0);
            rank.Last().Should().Be(2);
        }

        [Fact]
        public void HNSW()
        {
            var index = VectorSet<float>.CreateHNSW(_context, 4);
            index.Add([0, 1, 1, 1]);
            index.Add([0, 0, 0, 0]);
            index.Add([0, -1, -1, -1]);

            var rank = index.Rank([0, 2, 2, 2]).ToArray();
            rank.First().Should().Be(0);
            rank.Last().Should().Be(2);
        }

        [Fact]
        public void RandomProjection()
        {
            var index = VectorSet<float>.CreateRandomProjection(_context.LinearAlgebraProvider, 4, 3);
            index.Add([0, 1, 1, 1]);
            index.Add([0, 0, 0, 0]);
            index.Add([0, -1, -1, -1]);

            var rank = index.Rank([0, 2, 2, 2]).ToArray();
            rank.First().Should().Be(0);
            rank.Last().Should().Be(2);
        }

        [Fact]
        public void BallTree()
        {
            var index = VectorSet<float>.CreateKnnSearch(4, x => x.BallTreeSearch());
            index.Add([0, 1, 1, 1]);
            index.Add([0, 0, 0, 0]);
            index.Add([0, -1, -1, -1]);

            var rank = index.Rank([0, 2, 2, 2]).ToArray();
            rank.First().Should().Be(0);
            rank.Last().Should().Be(2);
        }

        [Fact]
        public void KDTree()
        {
            var index = VectorSet<float>.CreateKnnSearch(4, x => x.KDTreeSearch());
            index.Add([0, 1, 1, 1]);
            index.Add([0, 0, 0, 0]);
            index.Add([0, -1, -1, -1]);

            var rank = index.Rank([0, 2, 2, 2]).ToArray();
            rank.First().Should().Be(0);
            rank.Last().Should().Be(2);
        }

        [Fact]
        public void BitCompression()
        {
            var index = VectorSet<float>.CreateBitCompressionIndex(4);
            index.Add([0, 1, 1, 1]);
            index.Add([0, 0, 0, 0]);
            index.Add([0, -1, -1, -1]);

            var rank = index.Rank([0, 2, 2, 2]).ToArray();
            rank.First().Should().Be(0);
            rank.Last().Should().Be(2);
        }

        // ---- Closest contract: one index per input vector, nearest first ----

        [Fact]
        public void FlatClosest()
        {
            using var index = VectorSet<float>.CreateFlat(4, DistanceMetric.Euclidean);
            index.Add([0, 0, 0, 0]);
            index.Add([10, 10, 10, 10]);
            index.Add([20, 20, 20, 20]);

            var closest = index.Closest(
                _context.CreateReadOnlyVector(1f, 1f, 1f, 1f),   // nearest 0
                _context.CreateReadOnlyVector(19f, 19f, 19f, 19f) // nearest 2
            );
            closest.Should().BeEquivalentTo([0U, 2U]);
        }

        [Fact]
        public void BitCompressionClosest()
        {
            using var index = VectorSet<float>.CreateBitCompressionIndex(4);
            index.Add([1, 1, 1, 1]);      // signature 1111
            index.Add([-1, -1, -1, -1]);  // signature 0000
            index.Add([1, -1, 1, -1]);    // signature 1010

            var closest = index.Closest(
                _context.CreateReadOnlyVector(1f, 1f, 1f, 1f),    // 1111 → exact match with 0
                _context.CreateReadOnlyVector(-1f, -1f, -1f, 1f)  // 0001 → nearest 0000 (index 1)
            );
            closest.Should().BeEquivalentTo([0U, 1U]);
        }

        [Fact]
        public void BitCompressionClosestRejectsWrongLength()
        {
            using var index = VectorSet<float>.CreateBitCompressionIndex(4);
            index.Add([1, 1, 1, 1]);
            Assert.Throws<ArgumentException>(() => { _ = index.Closest(_context.CreateReadOnlyVector(1f, 1f, 1f)); });
        }

        [Fact]
        public void KnnSearchClosest()
        {
            using var index = VectorSet<float>.CreateKnnSearch(4, x => x.BallTreeSearch());
            index.Add([0, 0, 0, 0]);
            index.Add([10, 10, 10, 10]);
            index.Add([20, 20, 20, 20]);

            // More stored vectors than queries: the previous implementation wrote results
            // indexed by stored vector id and threw IndexOutOfRangeException here.
            var closest = index.Closest(
                _context.CreateReadOnlyVector(1f, 1f, 1f, 1f),
                _context.CreateReadOnlyVector(19f, 19f, 19f, 19f)
            );
            closest.Should().BeEquivalentTo([0U, 2U]);
        }

        [Fact]
        public void HNSWClosest()
        {
            using var index = VectorSet<float>.CreateHNSW(_context, 4, DistanceMetric.Euclidean);
            index.Add([0, 1, 1, 1]);
            index.Add([0, 0, 0, 0]);
            index.Add([0, -1, -1, -1]);

            var closest = index.Closest(
                _context.CreateReadOnlyVector(0f, 2f, 2f, 2f),   // parallel to vector 0
                _context.CreateReadOnlyVector(0f, -2f, -2f, -2f) // parallel to vector 2
            );
            closest.Should().BeEquivalentTo([0U, 2U]);
        }

        [Fact]
        public void RandomProjectionClosest()
        {
            using var index = VectorSet<float>.CreateRandomProjection(_context.LinearAlgebraProvider, 4, 3);
            index.Add([0, 1, 1, 1]);
            index.Add([0, 0, 0, 0]);
            index.Add([0, -1, -1, -1]);

            // Projections are linear, so scaled queries stay parallel to the same stored
            // vectors and the nearest-neighbour mapping is preserved.
            var closest = index.Closest(
                _context.CreateReadOnlyVector(0f, 2f, 2f, 2f),
                _context.CreateReadOnlyVector(0f, -2f, -2f, -2f)
            );
            closest.Should().BeEquivalentTo([0U, 2U]);
        }

        [Fact]
        public void PreCalculatedEmbeddingClosest()
        {
            var lap = _context.LinearAlgebraProvider;
            // 4 → 2 embedding that keeps the first two coordinates; the index takes
            // ownership of the weights and bias and disposes them with itself.
            var weights = lap.CreateMatrix(4, 2, (row, col) => row == col && row < 2 ? 1f : 0f);
            var bias = lap.CreateVector(2, 0f);
            using var index = VectorSet<float>.CreateFromPreCalculatedEmbedding(weights, bias, DistanceMetric.Euclidean);

            index.Add([0, 0, 9, 9]);   // embedding (0, 0)
            index.Add([5, 5, 9, 9]);   // embedding (5, 5)

            var closest = index.Closest(
                _context.CreateReadOnlyVector(1f, 1f, 0f, 0f), // embedding (1, 1) → nearest (0, 0)
                _context.CreateReadOnlyVector(4f, 4f, 0f, 0f)  // embedding (4, 4) → nearest (5, 5)
            );
            closest.Should().BeEquivalentTo([0U, 1U]);
        }
    }
}
