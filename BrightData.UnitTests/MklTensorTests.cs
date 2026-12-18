using BrightData.LinearAlgebra;
using BrightData.MKL;
using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    /// <summary>
    /// Verifies the MKL tensor types survive operations that route through
    /// <c>Create(INumericSegment)</c> (Clone/Map/Add/etc.) instead of downgrading to the
    /// generic <c>MutableTensor3D/4D</c> base type.
    /// </summary>
    public class MklTensorTests : CpuBase
    {
        [Fact]
        public void Tensor3DClonePreservesMklType()
        {
            using var t = _mkl.CreateTensor3D(2, 3, 4, false);
            t.Should().BeOfType<MklTensor3D>();
            using var clone = t.Clone();
            clone.Should().BeOfType<MklTensor3D>();
        }

        [Fact]
        public void Tensor4DClonePreservesMklType()
        {
            using var t = _mkl.CreateTensor4D(2, 2, 3, 4, false);
            t.Should().BeOfType<MklTensor4D>();
            using var clone = t.Clone();
            clone.Should().BeOfType<MklTensor4D>();
        }
    }
}