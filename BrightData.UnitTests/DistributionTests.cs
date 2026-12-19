using System;
using System.Linq;
using AwesomeAssertions;
using BrightData.UnitTests.Helper;
using Xunit;

namespace BrightData.UnitTests
{
    public class DistributionTests : UnitTestBase
    {
        [Fact]
        public void Bernoulli_ValidProbabilitySamplesZeroOrOne()
        {
            var distribution = _context.CreateBernoulliDistribution(0.5f);
            for (var i = 0; i < 100; i++)
                distribution.Sample().Should().BeOneOf(0u, 1u);
        }

        [Theory]
        [InlineData(-0.1f)]
        [InlineData(1.1f)]
        [InlineData(float.NaN)]
        public void Bernoulli_InvalidProbabilityThrows(float probability)
        {
            var a = () => _context.CreateBernoulliDistribution(probability);
            a.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void Binomial_SamplesWithinTrialCount()
        {
            var distribution = _context.CreateBinomialDistribution(0.5f, 10);
            for (var i = 0; i < 100; i++) {
                var sample = distribution.Sample();
                sample.Should().BeInRange(0u, 10u);
            }
        }

        [Theory]
        [InlineData(-0.5f)]
        [InlineData(2f)]
        public void Binomial_InvalidProbabilityThrows(float probability)
        {
            var a = () => _context.CreateBinomialDistribution(probability, 5);
            a.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void Categorical_SamplesWithinRange()
        {
            var distribution = _context.CreateCategoricalDistribution([1f, 1f, 2f]);
            for (var i = 0; i < 100; i++)
                distribution.Sample().Should().BeOneOf(0u, 1u, 2u);
        }

        [Fact]
        public void Categorical_EmptyValuesThrows()
        {
            var a = () => _context.CreateCategoricalDistribution([]);
            a.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void Categorical_NegativeValueThrows()
        {
            var a = () => _context.CreateCategoricalDistribution([1f, -0.5f]);
            a.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void Categorical_NaNValueThrows()
        {
            var a = () => _context.CreateCategoricalDistribution([1f, float.NaN]);
            a.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void Categorical_ZeroTotalThrows()
        {
            var a = () => _context.CreateCategoricalDistribution([0f, 0f]);
            a.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void Continuous_SamplesWithinBounds()
        {
            var distribution = _context.CreateContinuousDistribution<float>(0f, 10f);
            for (var i = 0; i < 100; i++) {
                var sample = distribution.Sample();
                sample.Should().BeInRange(0f, 10f);
            }
        }

        [Fact]
        public void Continuous_ReversedBoundsThrow()
        {
            var a = () => _context.CreateContinuousDistribution<float>(10f, 0f);
            a.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void Continuous_NaNBoundsThrow()
        {
            var a = () => _context.CreateContinuousDistribution<float>(float.NaN, 1f);
            a.Should().Throw<ArgumentException>();

            var b = () => _context.CreateContinuousDistribution<float>(0f, float.NaN);
            b.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void DiscreteUniform_SamplesWithinBounds()
        {
            var distribution = _context.CreateDiscreteUniformDistribution(5, 10);
            for (var i = 0; i < 100; i++) {
                var sample = distribution.Sample();
                sample.Should().BeInRange(5, 9);
            }
        }

        [Fact]
        public void DiscreteUniform_InvalidRangeThrows()
        {
            var a = () => _context.CreateDiscreteUniformDistribution(10, 10);
            a.Should().Throw<ArgumentException>();

            var b = () => _context.CreateDiscreteUniformDistribution(10, 5);
            b.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void DiscreteUniform_RangeWiderThanIntMaxThrows()
        {
            // int.MinValue to int.MaxValue spans more than int.MaxValue values, which would
            // overflow the int subtraction used to compute the sample range
            var a = () => _context.CreateDiscreteUniformDistribution(int.MinValue, int.MaxValue);
            a.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void Exponential_SamplesAreNonNegativeAndMeanIsInverseLambda()
        {
            var lambda = 2f;
            var distribution = _context.CreateExponentialDistribution<float>(lambda);

            var samples = Enumerable.Range(0, 10000).Select(_ => distribution.Sample()).ToArray();

            samples.Should().OnlyContain(s => s >= 0);
            // mean of an exponential with rate lambda is 1 / lambda
            samples.Average().Should().BeApproximately(1f / lambda, 0.1f);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-1f)]
        [InlineData(float.NaN)]
        public void Exponential_InvalidLambdaThrows(float lambda)
        {
            var a = () => _context.CreateExponentialDistribution<float>(lambda);
            a.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void Normal_SamplesAreFinite()
        {
            var distribution = _context.CreateNormalDistribution<float>(0f, 1f);
            for (var i = 0; i < 100; i++)
                float.IsNaN(distribution.Sample()).Should().BeFalse();
        }

        [Theory]
        [InlineData(-1f)]
        [InlineData(float.NaN)]
        public void Normal_NegativeStdDevThrows(float stdDev)
        {
            var a = () => _context.CreateNormalDistribution<float>(0f, stdDev);
            a.Should().Throw<ArgumentOutOfRangeException>();
        }
    }
}