using System;

namespace BrightData.Distribution
{
    /// <summary>
    /// Bernoulli distribution - https://en.wikipedia.org/wiki/Bernoulli_distribution
    /// </summary>
    /// <param name="context"></param>
    /// <param name="probability">Chance of sampling 1; must be between 0 and 1 (inclusive)</param>
    internal class BernoulliDistribution(BrightDataContext context, float probability) : INonNegativeDiscreteDistribution
    {
        public float Probability { get; } = ValidateProbability(probability);

        public uint Sample() => context.NextRandomFloat() < Probability ? (uint)1 : 0;

        static float ValidateProbability(float probability)
        {
            if (float.IsNaN(probability) || probability < 0f || probability > 1f)
                throw new ArgumentOutOfRangeException(nameof(probability), "Probability must be between 0 and 1 (inclusive)");
            return probability;
        }
    }
}
