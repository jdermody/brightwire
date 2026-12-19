using System;
using System.IO;
using System.Linq;
using BrightData.LinearAlgebra.VectorIndexing;
using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    /// <summary>
    /// Tests for the vector storage backends and the on-disk VectorSet factory overloads.
    /// </summary>
    public class VectorStorageTests : UnitTestBase
    {
        [Fact]
        public void InMemoryStorage_RejectsZeroVectorSize()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => VectorSet<float>.GetStorage(VectorStorageType.InMemory, 0, null));
        }

        [Fact]
        public void InMemoryStorage_DisposeBlocksAccessAndIsIdempotent()
        {
            var storage = VectorSet<float>.GetStorage(VectorStorageType.InMemory, 4, 2);
            storage.Add([1, 2, 3, 4]);
            storage.Add([5, 6, 7, 8]);
            storage.Size.Should().Be(2);
            storage[1][0].Should().Be(5);

            storage.Dispose();
            Assert.Throws<ObjectDisposedException>(() => { _ = storage[0]; });
            Assert.Throws<ObjectDisposedException>(() => storage.Add([1, 2, 3, 4]));
            storage.Dispose(); // idempotent
        }

        [Fact]
        public void DiskStorage_RejectsInvalidArguments()
        {
            Assert.Throws<ArgumentException>(
                () => VectorSet<float>.GetStorage(VectorStorageType.OnDisk, 4, null, ""));
            // vectorSize is validated before the file is opened, so no file is created.
            Assert.Throws<ArgumentOutOfRangeException>(
                () => VectorSet<float>.GetStorage(VectorStorageType.OnDisk, 0, null, "unused.bin"));
        }

        [Fact]
        public void DiskStorage_BoundsChecksAndDisposal()
        {
            var path = Path.Combine(Path.GetTempPath(), $"brightdata-storage-{Guid.NewGuid():N}.bin");
            try
            {
                var storage = VectorSet<float>.GetStorage(VectorStorageType.OnDisk, 4, null, path);
                storage.Add([1, 2, 3, 4]);
                storage.Add([5, 6, 7, 8]);
                storage.Size.Should().Be(2);
                storage[1][0].Should().Be(5);
                storage[0][3].Should().Be(4);

                Assert.Throws<ArgumentOutOfRangeException>(() => { _ = storage[2]; });
                Assert.Throws<ArgumentOutOfRangeException>(() => storage.Get(9));
                Assert.Throws<ArgumentException>(() => storage.Add([1, 2, 3]));

                storage.Dispose();
                Assert.Throws<ObjectDisposedException>(() => { _ = storage[0]; });
                storage.Dispose(); // idempotent
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void OnDiskFlatIndex_RoundTripsAcrossInstances()
        {
            var path = Path.Combine(Path.GetTempPath(), $"brightdata-vectors-{Guid.NewGuid():N}.bin");
            try
            {
                using (var set = VectorSet<float>.CreateFlat(4, path, DistanceMetric.Euclidean))
                {
                    set.Add([0, 0, 0, 0]);
                    set.Add([1, 1, 1, 1]);
                    set.Size.Should().Be(2);
                    set.Rank([0.9f, 0.9f, 0.9f, 0.9f]).First().Should().Be(1);
                    set.Closest(_context.CreateReadOnlyVector(0.1f, 0f, 0f, 0f))[0].Should().Be(0);
                }

                // Vectors persist: a fresh instance over the same file recovers them.
                using var reopened = VectorSet<float>.CreateFlat(4, path, DistanceMetric.Euclidean);
                reopened.Size.Should().Be(2);
                reopened.Get(1)[0].Should().Be(1);
                reopened.Rank([0.1f, 0.1f, 0.1f, 0.1f]).First().Should().Be(0);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void OnDiskStorageType_WithoutPathThrows()
        {
            Assert.Throws<NotSupportedException>(
                () => VectorSet<float>.CreateFlat(4, storageType: VectorStorageType.OnDisk));
            Assert.Throws<NotSupportedException>(
                () => VectorSet<float>.CreateBitCompressionIndex(4, storageType: VectorStorageType.OnDisk));
            Assert.Throws<NotSupportedException>(
                () => VectorSet<float>.GetStorage(VectorStorageType.OnDisk, 4, null));
        }

        [Fact]
        public void VectorSet_DisposeIsIdempotent()
        {
            var set = VectorSet<float>.CreateFlat(4);
            set.Add([0, 1, 1, 1]);
            set.Dispose();
            set.Dispose(); // must not throw
        }
    }
}