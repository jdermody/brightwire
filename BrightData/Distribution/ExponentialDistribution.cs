using System;
using System.Numerics;

namespace BrightData.Distribution
{
    /// <summary>
    /// Exponential distribution - https://en.wikipedia.org/wiki/Exponential_distribution
    /// </summary>
    /// <remarks>
    /// Lambda is the <i>rate</i> parameter (lambda), so the mean of the distribution is 1 / lambda.
    /// The inverse-CDF method samples -ln(U) / lambda for U uniform on (0, 1].
    /// </remarks>
    /// <param name="context"></param>
    /// <param name="lambda">Rate parameter; must be positive (defaults to 1 if null)</param>
    internal class ExponentialDistribution<T>(BrightDataContext context, T? lambda) : IContinuousDistribution<T>
        where T : unmanaged, INumber<T>, IBinaryFloatingPointIeee754<T>
    {
        public T Lambda { get; } = ValidateLambda(lambda ?? T.One);

        public T Sample()
        {
            T r;
            do {
                r = context.NextRandom<T>();
            } while (r == T.Zero);
            // inverse CDF: F^-1(U) = -ln(U) / lambda
            return -T.Log(r) / Lambda;
        }

        static T ValidateLambda(T lambda)
        {
            if (T.IsNaN(lambda) || lambda <= T.Zero)
                throw new ArgumentOutOfRangeException(nameof(lambda), "Lambda must be positive");
            return lambda;
        }
    }
}
