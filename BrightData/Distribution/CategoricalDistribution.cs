using System;
using System.Collections.Generic;

namespace BrightData.Distribution
{
    /// <summary>
    /// Categorical distribution - https://en.wikipedia.org/wiki/Categorical_distribution
    /// </summary>
    internal class CategoricalDistribution : INonNegativeDiscreteDistribution
    {
        readonly BrightDataContext _context;

        public CategoricalDistribution(BrightDataContext context, IEnumerable<float> categoricalValues)
        {
            _context = context;

            if (categoricalValues is null)
                throw new ArgumentNullException(nameof(categoricalValues));

            // materialise once so the values can be validated before the cumulative table is built
            float[] values = categoricalValues as float[] ?? [.. categoricalValues];
            if (values.Length == 0)
                throw new ArgumentException("At least one categorical value is required", nameof(categoricalValues));

            float cumulativeTotal = 0;
            CumulativeValues = new float[values.Length];
            for (var i = 0; i < values.Length; i++) {
                var value = values[i];
                // weights must be finite and non-negative: a negative or NaN weight would make the
                // cumulative table meaningless, and an infinite weight would poison the sample arithmetic
                if (float.IsNaN(value) || value < 0 || float.IsInfinity(value))
                    throw new ArgumentOutOfRangeException(nameof(categoricalValues), "Categorical values must be finite and non-negative");
                cumulativeTotal += value;
                CumulativeValues[i] = cumulativeTotal;
            }

            // a zero (or overflowing) total carries no probability mass - reject it here rather than
            // letting Sample() silently degenerate to a single category
            if (cumulativeTotal <= 0 || float.IsInfinity(cumulativeTotal))
                throw new ArgumentException("Categorical values must sum to a positive, finite total", nameof(categoricalValues));

            CumulativeTotal = cumulativeTotal;
        }

        public float[] CumulativeValues { get; }

        public float CumulativeTotal { get; }

        public uint Sample()
        {
            var total = _context.NextRandomFloat() * CumulativeTotal;
            var index = 0;

            // linear scan is deliberate: the real call sites have only a handful of categories
            // (e.g. the 3-way random-projection distribution), where a scan beats a binary search.
            // The bound is clamped to the last entry so that float rounding of the product can
            // never push the index past the end (which would throw from inside Sample()).
            while (index < CumulativeValues.Length - 1 && total > CumulativeValues[index])
                index++;

            return (uint)index;
        }
    }
}
