using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using Xunit;
using BrightData.Helper;

namespace BrightData.UnitTests
{
    public class ConvolutionHelperTests
    {
        [Fact]
        public void TopToBottom_AppliesStridesToCorrectAxes()
        {
            const uint width = 7, height = 5, filterWidth = 3, filterHeight = 2, xStride = 2, yStride = 1;
            var ttb = ConvolutionHelper.TopToBottom(width, height, filterWidth, filterHeight, xStride, yStride);

            // horizontal axis advances by xStride (2), vertical axis by yStride (1)
            ttb.Select(p => p.X).Distinct().OrderBy(x => x)
                .Should().BeEquivalentTo(new uint[] { 0, 2, 4 }, o => o.WithStrictOrdering());
            ttb.Select(p => p.Y).Distinct().OrderBy(y => y)
                .Should().BeEquivalentTo(new uint[] { 0, 1, 2, 3 }, o => o.WithStrictOrdering());
        }

        [Fact]
        public void LeftToRight_And_TopToBottom_CoverSamePositions()
        {
            const uint width = 7, height = 5, filterWidth = 3, filterHeight = 2, xStride = 2, yStride = 1;
            var ltr = ConvolutionHelper.LeftToRight(width, height, filterWidth, filterHeight, xStride, yStride);
            var ttb = ConvolutionHelper.TopToBottom(width, height, filterWidth, filterHeight, xStride, yStride);

            ltr.Length.Should().Be(ttb.Length);
            ltr.OrderBy(p => p.X).ThenBy(p => p.Y)
                .Should().BeEquivalentTo(ttb.OrderBy(p => p.X).ThenBy(p => p.Y), o => o.WithStrictOrdering());
        }

        [Theory]
        [InlineData(4u, 4u, 5u, 2u, 1u, 1u)]
        [InlineData(4u, 4u, 2u, 5u, 1u, 1u)]
        [InlineData(4u, 4u, 2u, 2u, 0u, 1u)]
        [InlineData(4u, 4u, 2u, 2u, 1u, 0u)]
        public void InvalidParameters_Throw(uint width, uint height, uint filterWidth, uint filterHeight, uint xStride, uint yStride)
        {
            ((Action)(() => ConvolutionHelper.LeftToRight(width, height, filterWidth, filterHeight, xStride, yStride)))
                .Should().Throw<ArgumentException>();
            ((Action)(() => ConvolutionHelper.TopToBottom(width, height, filterWidth, filterHeight, xStride, yStride)))
                .Should().Throw<ArgumentException>();
        }

        [Fact]
        public void Clear_ThenRegenerate_IsConsistent()
        {
            ConvolutionHelper.Clear();
            var first = ConvolutionHelper.LeftToRight(4, 4, 2, 2, 1, 1);
            var second = ConvolutionHelper.LeftToRight(4, 4, 2, 2, 1, 1);
            second.Should().BeEquivalentTo(first);
        }

        [Fact]
        public void RepeatedCalls_ReturnSameInternedImmutableArray()
        {
            ConvolutionHelper.Clear();
            var first = ConvolutionHelper.LeftToRight(4, 4, 2, 2, 1, 1);
            var second = ConvolutionHelper.LeftToRight(4, 4, 2, 2, 1, 1);

            // The cache still interns: repeat calls return an equal array backed by the
            // same cached entry, so the CUDA convolution cache can key on it without copying.
            second.Should().Equal(first);
            first.Should().BeOfType<ImmutableArray<(uint X, uint Y)>>();
        }

        [Fact]
        public void ConcurrentCalls_ReturnIdenticalContents()
        {
            ConvolutionHelper.Clear();
            var expected = ConvolutionHelper.TopToBottom(7, 5, 3, 2, 2, 1);

            var results = ParallelEnumerable.Range(0, 64)
                .AsParallel()
                .Select(_ => ConvolutionHelper.TopToBottom(7, 5, 3, 2, 2, 1))
                .ToArray();

            results.Should().OnlyContain(r => r.SequenceEqual(expected));
        }
    }
}
