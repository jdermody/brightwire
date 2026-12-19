using System;

namespace BrightData.Distribution
{
    /// <summary>
    /// Discrete uniform distribution - https://en.wikipedia.org/wiki/Discrete_uniform_distribution
    /// </summary>
    internal class DiscreteUniformDistribution : IDiscreteDistribution
    {
        readonly BrightDataContext _context;

        public DiscreteUniformDistribution(BrightDataContext context, int inclusiveLowerBound, int exclusiveUpperBound)
        {
            // an empty range (lower >= upper) is invalid - reject it here so the error surfaces at construction
            // time rather than as an ArgumentOutOfRangeException deep inside Sample()
            if (inclusiveLowerBound >= exclusiveUpperBound)
                throw new ArgumentException("Lower bound was greater than or equal to upper bound");

            // compute the span in long: subtracting two ints can overflow (e.g. int.MinValue to int.MaxValue),
            // and the underlying Random.Next only supports a span up to int.MaxValue, so reject anything wider
            long size = (long)exclusiveUpperBound - inclusiveLowerBound;
            if (size > int.MaxValue)
                throw new ArgumentException("Range is too wide to sample; it must span at most int.MaxValue values");

            From = inclusiveLowerBound;
            Size = (int)size;
            _context = context;
        }

        public int From { get; }
        public int Size { get; }

        public int Sample() => From + (int)_context.RandomIndex(Size);
    }
}
