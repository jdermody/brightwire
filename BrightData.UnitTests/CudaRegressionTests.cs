using System;
using System.Linq;
using AwesomeAssertions;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using Xunit;

namespace BrightData.UnitTests
{
    /// <summary>
    /// Regression tests for confirmed BrightData.Cuda defects:
    /// 1. Softmax returned all zeros for segment sizes that are exact multiples of the
    ///    kernel block size (N = 1024), because the reduction launched one extra empty
    ///    block whose FindMinAndMax kernel wrote FLT_MAX/FLT_MIN sentinels into the
    ///    merged reduction buffer.
    /// 2. CosineDistance accumulated into a recycled, non-zeroed pool buffer via
    ///    atomicAdd, so consecutive calls with different inputs returned wrong results.
    /// 3. Disposing view segments (GetColumn/GetReadOnlyColumn/Split) over-released the
    ///    owner's device memory, recycling it while the owner was still alive.
    /// 4. SoftmaxDerivativePerRow had a reference count off-by-one: the shared backing
    ///    block was recycled when the second-to-last derivative was disposed.
    /// 5. CopyToDevice(span, offset) treated the offset as a source offset (or over-copied),
    ///    so CopyFrom with a non-zero target offset lost data.
    /// </summary>
    [Collection("Cuda")]
    public class CudaRegressionTests : CudaBase
    {
        // ---- Defect 1: extra empty reduction block at N-multiple sizes ----

        [Theory]
        [InlineData(1024u)]
        [InlineData(2048u)]
        [InlineData(4096u)]
        public void SoftmaxNormalisesAtBlockMultipleSizes(uint size)
        {
            using var segment = _cuda.CreateSegment(size, i => MathF.Sin(i * 0.01f) * 2f);
            using var softmax = _cuda.Softmax(segment);
            var values = softmax.ToNewArray();
            values.Sum().Should().BeApproximately(1f, 1e-4f, $"softmax of a {size}-element segment should sum to 1");
            values.Max().Should().BeGreaterThan(0f, "softmax output should not collapse to zero");
        }

        [Theory]
        [InlineData(100u)]
        [InlineData(1023u)]
        [InlineData(1025u)]
        public void SoftmaxNormalisesAtNonBlockMultipleSizes(uint size)
        {
            using var segment = _cuda.CreateSegment(size, i => MathF.Sin(i * 0.01f) * 2f);
            using var softmax = _cuda.Softmax(segment);
            softmax.ToNewArray().Sum().Should().BeApproximately(1f, 1e-4f);
        }

        [Theory]
        [InlineData(1u)]
        [InlineData(100u)]
        [InlineData(1023u)]
        [InlineData(1024u)]
        [InlineData(1025u)]
        [InlineData(2048u)]
        [InlineData(4097u)]
        public void ReductionsAndElementwiseKernelsAreCorrectAtBlockBoundaries(uint size)
        {
            // Small integers: every intermediate sum is exactly representable in float,
            // so host and GPU results must agree regardless of reduction order.
            var values = Enumerable.Range(0, (int)size).Select(i => (float)(i % 8)).ToArray();
            using var segment = _cuda.CreateSegment(values);

            var expectedSum = values.Sum(v => (double)v);
            _cuda.Sum(segment).Should().BeApproximately((float)expectedSum, 1e-3f, "SumValues reduction");
            _cuda.L1Norm(segment).Should().BeApproximately((float)expectedSum, 1e-3f, "L1Norm (Abs + SumValues)");
            _cuda.Average(segment).Should().BeApproximately((float)(expectedSum / size), 1e-4f, "Average (SumValues)");

            var mean = expectedSum / size;
            var expectedStdDev = Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / size);
            _cuda.StdDev(segment, null).Should().BeApproximately((float)expectedStdDev, 1e-4f, "FindStdDev reduction");

            // Elementwise InvokeManual kernels at the same boundaries.
            var positive = Enumerable.Range(0, (int)size).Select(i => 0.25f + (i % 8) * 0.25f).ToArray();
            using var positiveSegment = _cuda.CreateSegment(positive);
            using var expSegment = _cuda.Exp(positiveSegment);
            var expValues = expSegment.ToNewArray();
            for (var i = 0; i < expValues.Length; i++)
                expValues[i].Should().BeApproximately(MathF.Exp(positive[i]), MathF.Exp(positive[i]) * 1e-4f + 1e-6f, $"Exp element {i}");

            using var logSegment = _cuda.Log(positiveSegment);
            var logValues = logSegment.ToNewArray();
            for (var i = 0; i < logValues.Length; i++)
                logValues[i].Should().BeApproximately(MathF.Log(positive[i]), 1e-4f, $"Log element {i}");
        }

        // ---- Defect 2: cosine distance accumulators not zeroed ----

        [Fact]
        public void CosineDistanceIsCorrectAcrossConsecutiveCallsWithDifferentInputs()
        {
            var rnd = new Random(2024);
            for (var call = 1; call <= 5; call++) {
                var x = Enumerable.Range(0, 64).Select(_ => (float)(rnd.NextDouble() * 2 - 1)).ToArray();
                var y = Enumerable.Range(0, 64).Select(_ => (float)(rnd.NextDouble() * 2 - 1)).ToArray();
                using var sx = _cuda.CreateSegment(x);
                using var sy = _cuda.CreateSegment(y);
                var expected = ReferenceCosineDistance(x, y);
                _cuda.CosineDistance(sx, sy).Should().BeApproximately(expected, 1e-3f, $"CosineDistance call {call}");
            }
        }

        static float ReferenceCosineDistance(float[] x, float[] y)
        {
            var aa = 0.0;
            var ab = 0.0;
            var bb = 0.0;
            for (var i = 0; i < x.Length; i++) {
                aa += (double)x[i] * x[i];
                ab += (double)x[i] * y[i];
                bb += (double)y[i] * y[i];
            }
            return (float)(1 - ab / Math.Sqrt(aa) / Math.Sqrt(bb));
        }

        // ---- Defect 3: view segment disposal over-releases owner memory ----

        [Fact]
        public void DisposingColumnViewsDoesNotReleaseOwningMatrix()
        {
            using var matrix = _cuda.CreateMatrix(4, 4, (r, c) => (float)(c * 4 + r) + 1);
            {
                using var column = matrix.GetColumn(1);
                column.ToNewArray().Should().BeEquivalentTo(new float[] { 5, 6, 7, 8 });
            }
            matrix.Segment.IsValid.Should().BeTrue("disposing a column view must not release the owning matrix memory");
            matrix.Segment.ToNewArray().Should().BeEquivalentTo(Enumerable.Range(1, 16).Select(i => (float)i));

            {
                using var column = matrix.GetReadOnlyColumn(2);
                column.ToNewArray().Should().BeEquivalentTo(new float[] { 9, 10, 11, 12 });
            }
            matrix.Segment.IsValid.Should().BeTrue("disposing a read-only column view must not release the owning matrix memory");
        }

        [Fact]
        public void DisposingSplitViewsDoesNotReleaseOwnerSegment()
        {
            using var segment = _cuda.CreateSegment(16, i => (float)(i + 1));
            foreach (var block in _cuda.Split(segment, 4))
                block.Dispose();
            segment.IsValid.Should().BeTrue("disposing split views must not release the owner segment");
            segment.ToNewArray().Should().BeEquivalentTo(Enumerable.Range(1, 16).Select(i => (float)i));
        }

        [Fact]
        public void DisposingTensorSlicesKeepsParentTensorValid()
        {
            using var data = _cuda.CreateSegment(8, i => (float)(i + 1));
            using var tensor = _cuda.CreateTensor3D(2, 2, 2, data);
            {
                using var slice = tensor.GetMatrix(0);
                slice.Segment.ToNewArray().Should().BeEquivalentTo(new float[] { 1, 2, 3, 4 });
            }
            tensor.Segment.IsValid.Should().BeTrue("disposing a matrix slice must not release the parent tensor");
            using var secondSlice = tensor.GetMatrix(1);
            secondSlice.Segment.ToNewArray().Should().BeEquivalentTo(new float[] { 5, 6, 7, 8 });
        }

        // ---- Defect 4: SoftmaxDerivativePerRow refcount off-by-one ----

        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        public void SoftmaxDerivativePerRowKeepsEveryDerivativeValidUntilDisposed(int rowCount)
        {
            using var matrix = _cuda.CreateMatrix((uint)rowCount, 4, (r, c) => (float)(r + c) * 0.1f);
            var rows = new IReadOnlyNumericSegment<float>[rowCount];
            for (var i = 0; i < rowCount; i++)
                rows[i] = matrix.GetReadOnlyRow((uint)i);
            var derivatives = matrix.SoftmaxDerivativePerRow(rows);
            foreach (var row in rows)
                row.Dispose();

            derivatives.Should().HaveCount(rowCount);
            for (var i = 0; i < rowCount; i++) {
                derivatives[i].IsValid.Should().BeTrue($"derivative {i} should start valid");
                derivatives[i].Size.Should().Be(4);
            }

            // Dispose every derivative but the last: the shared backing block must survive.
            for (var i = 0; i < rowCount - 1; i++)
                derivatives[i].Dispose();
            derivatives[rowCount - 1].IsValid.Should().BeTrue("the last derivative must remain valid until it is disposed");
            derivatives[rowCount - 1].Dispose();
        }

        // ---- Defect 5: span copy offset semantics ----

        [Fact]
        public void CopyFromWithTargetOffsetPlacesDataAtOffset()
        {
            using var segment = _cuda.CreateSegment(16, true);
            var source = Enumerable.Range(1, 8).Select(i => (float)i).ToArray();
            segment.CopyFrom(source, 8);
            var values = segment.ToNewArray();
            values.Take(8).Should().OnlyContain(v => v == 0f, "the region before the target offset must stay zero");
            values.Skip(8).Should().BeEquivalentTo(source, "the span must be copied to the target offset");
        }

        [Fact]
        public void CopyFromPartialSpanWithTargetOffsetDoesNotWriteBeyond()
        {
            using var segment = _cuda.CreateSegment(16, true);
            var source = new float[] { 1, 2, 3, 4 };
            segment.CopyFrom(source, 10);
            var values = segment.ToNewArray();
            values.Take(10).Should().OnlyContain(v => v == 0f);
            values.Skip(10).Take(4).Should().BeEquivalentTo(source);
            values.Skip(14).Should().OnlyContain(v => v == 0f, "the region beyond the copied span must stay zero");
        }

        [Fact]
        public void CopyBetweenSegmentsRespectsSourceAndTargetOffsets()
        {
            using var source = _cuda.CreateSegment(16, i => (float)(i + 1));
            using var target = _cuda.CreateSegment(16, true);
            source.CopyTo(target, 4, 8);
            var values = target.ToNewArray();
            values.Take(8).Should().OnlyContain(v => v == 0f);
            values.Skip(8).Take(8).Should().BeEquivalentTo(Enumerable.Range(5, 8).Select(i => (float)i));
        }
    }
}