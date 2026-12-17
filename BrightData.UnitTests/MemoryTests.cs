using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    [Collection("Cuda")]
    public class MemoryTests : CudaBase
    {
        [Fact]
        public void CudaMemoryLayerTest()
        {
#if DEBUG
            var matrix = _cuda.CreateMatrix(10, 10, false);
            _cuda.PushScope();
            var matrix2 = _cuda.CreateMatrix(10, 10, false);
            _cuda.PopScope();
            matrix2.Segment.IsValid.Should().BeFalse();
            matrix.Segment.IsValid.Should().BeTrue();
            matrix.Dispose();
            matrix.Segment.IsValid.Should().BeFalse();
#endif
        }
	}
}
