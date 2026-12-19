using System;
using System.Linq;
using BrightData.Helper;
using AwesomeAssertions;

namespace BrightData.UnitTests.Helper
{
    public class UnitTestBase : IDisposable
    {
        protected readonly BrightDataContext _context = new(null, 0);
        protected readonly ThreadSafeRandom _random = new(0);

        public IReadOnlyVector<float> CreateRandomVector(uint size = 32)
        {
            var rand = new ThreadSafeRandom();
            return _context.CreateReadOnlyVector(size, _ => Math<float>.Next(rand));
        }

        protected ReadOnlySpan<float> CreateFloatSpan(uint size = 32) => size.AsRange().Select(_ => _random.NextSingle()).ToArray();

        protected static void AssertSame(params float[] values)
        {
            var first = values[0];
            for(var i = 1; i < values.Length; i++)
                Math<float>.AreApproximatelyEqual(first, values[i]).Should().BeTrue();
        }

        protected static void AssertSameWithMaxDifference(int maxDifference, params float[] values)
        {
            var first = values[0];
            for(var i = 1; i < values.Length; i++)
                Math<float>.AreApproximatelyEqual(first, values[i], maxDifference).Should().BeTrue();
        }

        protected static void AssertSame<T>(params T[] tensors) where T: IHaveReadOnlyTensorSegment<float>
        {
            var first = tensors[0];
            for(var i = 1; i < tensors.Length; i++)
                Math<float>.AreApproximatelyEqual(first, tensors[i], 12).Should().BeTrue();
        }
        protected static void AssertSame(params INumericSegment<float>[] tensors)
        {
            var first = tensors[0];
            for(var i = 1; i < tensors.Length; i++)
                Math<float>.AreApproximatelyEqual(first, tensors[i]).Should().BeTrue();
        }

        protected static void AssertSame(params float[][] tensors)
        {
            var first = tensors[0];
            for(var i = 1; i < tensors.Length; i++)
                Math<float>.AreApproximatelyEqual(first, tensors[i]).Should().BeTrue();
        }

        protected static void AssertSameWithMaxDifference<T>(int maxDifference, params T[] tensors) where T: IHaveReadOnlyTensorSegment<float>
        {
            var first = tensors[0];
            for(var i = 1; i < tensors.Length; i++)
                Math<float>.AreApproximatelyEqual(first, tensors[i], maxDifference).Should().BeTrue();
        }

        /// <summary>
        /// Asserts that the given tensors hold approximately equal values using a combined
        /// relative + absolute tolerance. Unlike bit-exact comparison, this tolerates the reduced
        /// precision of GPU tensor-core math (TF32, ~1e-3 relative) versus full float32 on CPU/MKL,
        /// and stays reliable for near-zero results affected by catastrophic cancellation (where
        /// bit differences are misleadingly large).
        /// </summary>
        /// <param name="tensors">Tensors to compare; the first acts as the reference</param>
        /// <param name="relativeTolerance">Relative tolerance, applied to the larger magnitude of each pair</param>
        /// <param name="absoluteTolerance">Absolute tolerance (a floor), covering near-zero results</param>
        protected static void AssertTensorSegmentsApproximatelyEqual<T>(T[] tensors, float relativeTolerance = 5e-2f, float absoluteTolerance = 1e-1f)
            where T : IHaveReadOnlyTensorSegment<float>
        {
            var reference = tensors[0].ReadOnlySegment;
            for (var i = 1; i < tensors.Length; i++)
            {
                var other = tensors[i].ReadOnlySegment;
                reference.Size.Should().Be(other.Size, $"tensor {i} has {other.Size} elements but the reference has {reference.Size}");
                for (uint j = 0; j < reference.Size; j++)
                {
                    var expected = reference[j];
                    var actual = other[j];
                    var difference = Math.Abs(expected - actual);
                    var tolerance = absoluteTolerance + relativeTolerance * Math.Max(Math.Abs(expected), Math.Abs(actual));
                    difference.Should().BeLessThanOrEqualTo(tolerance, $"element {j} of tensor {i}: expected {expected} but got {actual}");
                }
            }
        }

        protected static void AssertSameAndThenDispose(params ITensor<float>[] tensors)
        {
            try {
                AssertSame(tensors);
            }
            finally {
                tensors.DisposeAll();
            }
        }
        protected static void AssertSameAndThenDispose(params INumericSegment<float>[] tensors)
        {
            try {
                AssertSame(tensors);
            }
            finally {
                tensors.DisposeAll();
            }
        }
        protected static void AssertSameAndThenDispose(params ITensor<float>[][] tensors)
        {
            try {
                var first = tensors[0];
                var size = first.Length;
                for (var i = 1; i < tensors.Length; i++) {
                    for(uint j = 0; j < size; j++)
                        Math<float>.AreApproximatelyEqual(first[j], tensors[i][j]).Should().BeTrue();
                }
            }
            finally {
                foreach(var item in tensors)
                    item.DisposeAll();
            }
        }
        protected static void AssertSameAndThenDispose(int maxDifference, params INumericSegment<float>[][] tensors)
        {
            try {
                var first = tensors[0];
                var size = first.Length;
                for (var i = 1; i < tensors.Length; i++) {
                    for (uint j = 0; j < size; j++) {
                        var v1 = first[j];
                        var v2 = tensors[i][j];
                        Math<float>.AreApproximatelyEqual(v1, v2, maxDifference).Should().BeTrue();
                    }
                }
            }
            finally {
                foreach(var item in tensors)
                    item.DisposeAll();
            }
        }

        public virtual void Dispose()
        {
            GC.SuppressFinalize(this);
            _context.Dispose();
        }
    }
}
