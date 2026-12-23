using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace BrightData.Helper
{
    /// <summary>
    /// Helper class to calculate convolutional indices
    /// </summary>
    public static class ConvolutionHelper
    {
        readonly record struct Convolution(uint Width, uint Height, uint FilterWidth, uint FilterHeight, uint StrideX, uint StrideY);
        // ImmutableArray so the cached lists can be shared between threads without any
        // caller being able to mutate (and thereby corrupt) the cached entry.
        static readonly ConcurrentDictionary<Convolution, ImmutableArray<(uint X, uint Y)>> LeftToRightCache = new();
        static readonly ConcurrentDictionary<Convolution, ImmutableArray<(uint X, uint Y)>> TopToBottomCache = new();

        static void Validate(uint width, uint height, uint filterWidth, uint filterHeight, uint xStride, uint yStride)
        {
            if (filterWidth > width)
                throw new ArgumentException($"Filter width ({filterWidth}) cannot exceed the input width ({width}).", nameof(filterWidth));
            if (filterHeight > height)
                throw new ArgumentException($"Filter height ({filterHeight}) cannot exceed the input height ({height}).", nameof(filterHeight));
            if (xStride == 0)
                throw new ArgumentOutOfRangeException(nameof(xStride), "X stride must be greater than zero.");
            if (yStride == 0)
                throw new ArgumentOutOfRangeException(nameof(yStride), "Y stride must be greater than zero.");
        }

        /// <summary>
        /// Generates convolution indices from left to right
        /// </summary>
        /// <param name="width">Input width</param>
        /// <param name="height">Input height</param>
        /// <param name="filterWidth">Filter width</param>
        /// <param name="filterHeight">Filter height</param>
        /// <param name="xStride">X Stride</param>
        /// <param name="yStride">Y Stride</param>
        /// <returns>Immutable array of (x, y) indices</returns>
        public static ImmutableArray<(uint X, uint Y)> LeftToRight(uint width, uint height, uint filterWidth, uint filterHeight, uint xStride, uint yStride)
        {
            Validate(width, height, filterWidth, filterHeight, xStride, yStride);
            var key = new Convolution(width, height, filterWidth, filterHeight, xStride, yStride);
            return LeftToRightCache.GetOrAdd(key, static k => BuildLeftToRight(k));
        }

        static ImmutableArray<(uint X, uint Y)> BuildLeftToRight(Convolution key)
        {
            var (width, height, filterWidth, filterHeight, xStride, yStride) = key;
            uint y = 0, x = 0;
            var ret = new List<(uint X, uint Y)>();

            while (y <= height - filterHeight) {
                ret.Add((x, y));

                // move the window along the row (horizontal axis uses the x stride)
                x += xStride;
                if (x > width - filterWidth) {
                    x = 0;
                    y += yStride;
                }
            }

            return ret.ToImmutableArray();
        }

        /// <summary>
        /// Generates convolution indices from top to bottom
        /// </summary>
        /// <param name="width">Input width</param>
        /// <param name="height">Input height</param>
        /// <param name="filterWidth">Filter width</param>
        /// <param name="filterHeight">Filter height</param>
        /// <param name="xStride">X Stride</param>
        /// <param name="yStride">Y Stride</param>
        /// <returns>Immutable array of (x, y) indices</returns>
        public static ImmutableArray<(uint X, uint Y)> TopToBottom(uint width, uint height, uint filterWidth, uint filterHeight, uint xStride, uint yStride)
        {
            Validate(width, height, filterWidth, filterHeight, xStride, yStride);
            var key = new Convolution(width, height, filterWidth, filterHeight, xStride, yStride);
            return TopToBottomCache.GetOrAdd(key, static k => BuildTopToBottom(k));
        }

        static ImmutableArray<(uint X, uint Y)> BuildTopToBottom(Convolution key)
        {
            var (width, height, filterWidth, filterHeight, xStride, yStride) = key;
            uint y = 0, x = 0;
            var ret = new List<(uint X, uint Y)>();

            while (x <= width - filterWidth) {
                ret.Add((x, y));

                // move the window down a column (vertical axis uses the y stride)
                y += yStride;
                if (y > height - filterHeight) {
                    y = 0;
                    // move to the next column (horizontal axis uses the x stride)
                    x += xStride;
                }
            }

            return ret.ToImmutableArray();
        }

        /// <summary>
        /// Clears the cached convolution index lists. Call this to release memory when many distinct
        /// convolution configurations have been generated over the lifetime of the process.
        /// </summary>
        public static void Clear()
        {
            LeftToRightCache.Clear();
            TopToBottomCache.Clear();
        }

        /// <inheritdoc />
        public delegate ImmutableArray<(uint X, uint Y)> ConvolutionalDelegate(uint width, uint height, uint filterWidth, uint filterHeight, uint xStride, uint yStride);

        /// <summary>
        /// Default convolutional direction
        /// </summary>
        // ReSharper disable once InconsistentNaming
        public static readonly ConvolutionalDelegate Default = LeftToRight;
    }
}
