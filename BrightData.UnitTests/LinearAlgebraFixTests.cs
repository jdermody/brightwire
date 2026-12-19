using System;
using System.IO;
using BrightData.Helper;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    /// <summary>
    /// A <see cref="MutableVector{T, LAP}"/> that exposes the protected <see cref="Shape"/> setter so the
    /// shape-validation logic can be unit tested directly.
    /// </summary>
    sealed class ShapeProbeVector : MutableVector<float, LinearAlgebraProvider<float>>
    {
        public ShapeProbeVector(INumericSegment<float> data, LinearAlgebraProvider<float> lap)
            : base(data, lap) { }

        /// <summary>Sets the shape via the inherited protected setter (exercises the validation logic).</summary>
        public void SetShape(uint[] shape) => Shape = shape;
    }

    /// <summary>
    /// Regression tests for the issues identified in the linear algebra code review: the vector
    /// <c>Shape</c> setter validation, the deserialization ordering the setter depends on, non-square
    /// <c>AddPadding</c>/<c>RemovePadding</c>, <c>GetColumnSpan</c> bounds checking, and the
    /// <c>CreateTensor3D/4D</c> span guards. Also locks in SVD reconstruction and FindDistances orientation.
    /// </summary>
    public class LinearAlgebraFixTests : UnitTestBase
    {
        readonly LinearAlgebraProvider<float> _lap;

        public LinearAlgebraFixTests() => _lap = _context.LinearAlgebraProvider;

        // ---------------------------------------------------------------------------
        // Issue #1: MutableVector.Shape setter used `&&` where `||` was required, so an
        // inconsistent shape was silently accepted (and an empty shape threw
        // IndexOutOfRangeException instead of ArgumentException).
        // ---------------------------------------------------------------------------

        [Fact]
        public void VectorShapeSetterAcceptsMatchingShape()
        {
            var segment = _lap.CreateSegment(5, true);
            using var vector = new ShapeProbeVector(segment, _lap);

            vector.SetShape([5]); // matches Size - must not throw
            vector.Size.Should().Be(5);
        }

        [Fact]
        public void VectorShapeSetterRejectsMismatchedSize()
        {
            var segment = _lap.CreateSegment(5, true);
            using var vector = new ShapeProbeVector(segment, _lap);

            // A length-1 shape whose value does not equal Size must be rejected.
            // The buggy `&&` short-circuited here (value.Length == 1) and never validated.
            Assert.Throws<ArgumentException>(() => vector.SetShape([3]));
        }

        [Fact]
        public void VectorShapeSetterRejectsWrongLength()
        {
            var segment = _lap.CreateSegment(5, true);
            using var vector = new ShapeProbeVector(segment, _lap);

            // A rank-2 shape is invalid for a vector even when value[0] happens to equal Size.
            // The buggy `&&` accepted this because (value.Length != 1) && (value[0] != Size) was false.
            Assert.Throws<ArgumentException>(() => vector.SetShape([5, 9]));
        }

        [Fact]
        public void VectorShapeSetterRejectsEmptyShape()
        {
            var segment = _lap.CreateSegment(5, true);
            using var vector = new ShapeProbeVector(segment, _lap);

            // An empty shape must raise ArgumentException, not IndexOutOfRangeException from value[0].
            Assert.Throws<ArgumentException>(() => vector.SetShape([]));
        }

        // ---------------------------------------------------------------------------
        // Issue #13: Initialize set Shape before Segment/ReadOnlySegment existed. The vector
        // Shape setter reads Size (=> ReadOnlySegment.Size), so the `||` fix above would
        // NullReferenceException during deserialization unless Shape is assigned last.
        // ---------------------------------------------------------------------------

        [Fact]
        public void VectorDeserialisationRoundTrips()
        {
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer);
            using var vector = _lap.CreateVector(new float[] { 1f, 2f, 3f, 4f, 5f });
            vector.WriteTo(writer);
            writer.Flush();

            buffer.Seek(0, SeekOrigin.Begin);
            using var reader = new BinaryReader(buffer);
            var deserialised = _context.Create<IVector<float>>(reader);
            deserialised.ToArray().Should().BeEquivalentTo(new[] { 1f, 2f, 3f, 4f, 5f });
            deserialised.Size.Should().Be(5);
        }

        [Fact]
        public void MatrixDeserialisationRoundTrips()
        {
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer);
            using var matrix = _lap.CreateMatrix(2, 3, (i, j) => (float)(i * 3 + j));
            matrix.WriteTo(writer);
            writer.Flush();

            buffer.Seek(0, SeekOrigin.Begin);
            using var reader = new BinaryReader(buffer);
            var deserialised = _context.Create<IMatrix<float>>(reader);
            deserialised.RowCount.Should().Be(2);
            deserialised.ColumnCount.Should().Be(3);
            deserialised.ToArray().Should().BeEquivalentTo(new float[] { 0f, 1f, 2f, 3f, 4f, 5f });
        }

        // ---------------------------------------------------------------------------
        // Issue #2: AddPadding/RemovePadding swapped the row/column indices, corrupting
        // (or reading out of range for) non-square tensors. Square tensors worked by symmetry.
        // ---------------------------------------------------------------------------

        [Fact]
        public void AddPaddingNonSquarePlacesValuesCorrectly()
        {
            // 1 x 2 x 3 tensor (depth 1, 2 rows, 3 columns) - deliberately non-square.
            using var tensor = _lap.CreateTensor3D(1, 2, 3, true);
            for (uint r = 0; r < 2; r++)
                for (uint c = 0; c < 3; c++)
                    tensor[0, r, c] = (r + 1) * 10 + (c + 1);

            using var padded = tensor.AddPadding(1);
            padded.Depth.Should().Be(1);
            padded.RowCount.Should().Be(4);    // 2 + 2
            padded.ColumnCount.Should().Be(5); // 3 + 2

            // Border must be zero.
            for (uint c = 0; c < 5; c++) {
                padded[0, 0, c].Should().Be(0f, $"top border row 0 col {c}");
                padded[0, 3, c].Should().Be(0f, $"bottom border row 3 col {c}");
            }
            for (uint r = 0; r < 4; r++) {
                padded[0, r, 0].Should().Be(0f, $"left border col 0 row {r}");
                padded[0, r, 4].Should().Be(0f, $"right border col 4 row {r}");
            }

            // Interior must equal the original, offset by the padding.
            for (uint r = 0; r < 2; r++)
                for (uint c = 0; c < 3; c++)
                    padded[0, r + 1, c + 1].Should().Be(tensor[0, r, c], $"interior [{r},{c}]");
        }

        [Fact]
        public void RemovePaddingNonSquareExtractsCorrectly()
        {
            // A 1 x 4 x 5 tensor filled with row*10 + col so every cell is identifiable.
            using var padded = _lap.CreateTensor3D(1, 4, 5, true);
            for (uint r = 0; r < 4; r++)
                for (uint c = 0; c < 5; c++)
                    padded[0, r, c] = r * 10 + c;

            using var stripped = padded.RemovePadding(1);
            stripped.Depth.Should().Be(1);
            stripped.RowCount.Should().Be(2);   // 4 - 2
            stripped.ColumnCount.Should().Be(3); // 5 - 2

            for (uint r = 0; r < 2; r++)
                for (uint c = 0; c < 3; c++)
                    stripped[0, r, c].Should().Be(padded[0, r + 1, c + 1], $"removed [{r},{c}]");
        }

        [Fact]
        public void PaddingRoundTripNonSquare()
        {
            using var tensor = _lap.CreateTensor3D(2, 3, 5, true);
            var index = 0;
            for (uint k = 0; k < 2; k++)
                for (uint r = 0; r < 3; r++)
                    for (uint c = 0; c < 5; c++)
                        tensor[k, r, c] = index++;

            using var padded = tensor.AddPadding(2);
            using var restored = padded.RemovePadding(2);

            restored.Depth.Should().Be(tensor.Depth);
            restored.RowCount.Should().Be(tensor.RowCount);
            restored.ColumnCount.Should().Be(tensor.ColumnCount);
            restored.Segment.ToNewArray().Should().BeEquivalentTo(tensor.Segment.ToNewArray());
        }

        [Fact]
        public void AddPaddingSquareUnchanged()
        {
            // Square tensors exercised the (correct) symmetric path before the fix too - guard against regression.
            using var tensor = _lap.CreateTensor3D(1, 3, 3, true);
            for (uint r = 0; r < 3; r++)
                for (uint c = 0; c < 3; c++)
                    tensor[0, r, c] = r * 3 + c + 1;

            using var padded = tensor.AddPadding(1);
            padded.RowCount.Should().Be(5);
            padded.ColumnCount.Should().Be(5);
            for (uint r = 0; r < 3; r++)
                for (uint c = 0; c < 3; c++)
                    padded[0, r + 1, c + 1].Should().Be(tensor[0, r, c]);
            padded[0, 0, 0].Should().Be(0f);
            padded[0, 4, 4].Should().Be(0f);
        }

        // ---------------------------------------------------------------------------
        // Issue #6: GetColumnSpan relied on Span.Slice for bounds checking, producing a
        // generic error instead of the ArgumentOutOfRangeException used by GetColumn.
        // ---------------------------------------------------------------------------

        [Fact]
        public void GetColumnSpanInRangeReturnsColumn()
        {
            using var matrix = _lap.CreateMatrix(3, 4, (i, j) => (float)(i + j));
            var span = matrix.GetColumnSpan(2);
            span.ToArray().Should().BeEquivalentTo(new[] { 2f, 3f, 4f }); // column 2: i+2 for i in 0..2
        }

        [Fact]
        public void GetColumnSpanOutOfRangeThrows()
        {
            using var matrix = _lap.CreateMatrix(3, 4, (i, j) => (float)(i + j));
            var ex = Assert.Throws<ArgumentOutOfRangeException>(() => matrix.GetColumnSpan(4));
            ex.ParamName.Should().Be("columnIndex");
        }

        // ---------------------------------------------------------------------------
        // Issue #8: CreateTensor3D<TT>/CreateTensor4D<TT> indexed [0] without an empty guard
        // (IndexOutOfRangeException) and leaked the created tensor on the size-mismatch path.
        // ---------------------------------------------------------------------------

        [Fact]
        public void CreateTensor3DFromEmptySpanThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() => _lap.CreateTensor3D(Span<IReadOnlyMatrix<float>>.Empty));
        }

        [Fact]
        public void CreateTensor4DFromEmptySpanThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() => _lap.CreateTensor4D(Span<IReadOnlyTensor3D<float>>.Empty));
        }

        [Fact]
        public void CreateTensor3DFromDifferentSizedMatricesThrows()
        {
            using var m1 = _lap.CreateMatrix(2, 3, false);
            using var m2 = _lap.CreateMatrix(3, 2, false);
            Assert.Throws<ArgumentException>(() => _lap.CreateTensor3D(new IReadOnlyMatrix<float>[] { m1, m2 }));
        }

        [Fact]
        public void CreateTensor3DFromMatchingMatricesSucceeds()
        {
            using var m1 = _lap.CreateMatrix(2, 3, (i, j) => (float)(i * 3 + j));
            using var m2 = _lap.CreateMatrix(2, 3, (i, j) => (float)(i * 3 + j + 100));
            using var tensor = _lap.CreateTensor3D(new IReadOnlyMatrix<float>[] { m1, m2 });
            tensor.Depth.Should().Be(2);
            tensor.RowCount.Should().Be(2);
            tensor.ColumnCount.Should().Be(3);
            tensor[0, 0, 0].Should().Be(0f);
            tensor[1, 0, 0].Should().Be(100f);
        }

        // ---------------------------------------------------------------------------
        // Issue #4 (behaviour preserved) + additional coverage: SVD must reconstruct A = U S V^T
        // for wide, tall and square matrices. The rename of the inverted `tall`/`wide` flag must
        // not change the maths.
        // ---------------------------------------------------------------------------

        [Fact]
        public void SvdReconstructsWideMatrix() => AssertSvdReconstructs(2, 3, (i, j) => (float)(i * 3 + j + 1));

        [Fact]
        public void SvdReconstructsTallMatrix() => AssertSvdReconstructs(3, 2, (i, j) => (float)(i * 2 + j + 1));

        [Fact]
        public void SvdReconstructsSquareMatrix() => AssertSvdReconstructs(3, 3, (i, j) => (float)((i + 1) * (j + 1)));

        [Fact]
        public void SvdReconstructsDiagonalMatrix() => AssertSvdReconstructs(3, 3, (i, j) => i == j ? (float)(i + 1) * 2 : 0f);

        void AssertSvdReconstructs(uint rows, uint columns, Func<uint, uint, float> value)
        {
            using var a = _lap.CreateMatrix(rows, columns, value);
            var (u, s, vt) = a.Svd();
            using (u)
            using (s)
            using (vt) {
                s.Size.Should().Be(Math.Min(rows, columns));
                u.RowCount.Should().Be(rows);
                vt.ColumnCount.Should().Be(columns);

                // Singular values must be non-negative and in descending order.
                for (uint i = 1; i < s.Size; i++)
                    s[i - 1].Should().BeGreaterThanOrEqualTo(s[i]);

                using var diag = _lap.CreateMatrix(s.Size, s.Size, (x, y) => x == y ? s[x] : 0f);
                using var us = u.Multiply(diag);
                using var recon = us.Multiply(vt);
                recon.RowCount.Should().Be(rows);
                recon.ColumnCount.Should().Be(columns);
                for (uint i = 0; i < rows; i++)
                    for (uint j = 0; j < columns; j++)
                        Math.Abs(a[i, j] - recon[i, j]).Should()
                            .BeLessThan(1e-2f, $"reconstruction [{i},{j}] expected {a[i, j]} got {recon[i, j]}");
            }
        }

        // ---------------------------------------------------------------------------
        // Issue #3: the matrix FindDistances doc claimed rows==first set, but both the CPU and
        // Cuda implementations size rows from `compareTo` (second set). Lock in the real contract.
        // ---------------------------------------------------------------------------

        [Fact]
        public void FindDistancesMatrixOrientationMatchesImplementation()
        {
            using var v0 = _lap.CreateVector(new float[] { 0f });
            using var v1 = _lap.CreateVector(new float[] { 10f });
            using var c0 = _lap.CreateVector(new float[] { 0f });
            using var c1 = _lap.CreateVector(new float[] { 5f });
            using var c2 = _lap.CreateVector(new float[] { 100f });

            IReadOnlyNumericSegment<float>[] vectors = [v0.Segment, v1.Segment];
            IReadOnlyNumericSegment<float>[] compareTo = [c0.Segment, c1.Segment, c2.Segment];

            using var result = _lap.FindDistances(vectors, compareTo, DistanceMetric.Euclidean);

            // rows come from compareTo (second set), columns from vectors (first set)
            result.RowCount.Should().Be(3);
            result.ColumnCount.Should().Be(2);
            // result[row, col] == distance(compareTo[row], vectors[col])
            result[0, 0].Should().Be(0f);
            result[0, 1].Should().Be(10f);
            result[1, 0].Should().Be(5f);
            result[2, 1].Should().Be(90f);
        }
    }
}