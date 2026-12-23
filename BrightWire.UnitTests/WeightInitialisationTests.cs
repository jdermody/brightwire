using System;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph.WeightInitialisation;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Statistical and guard tests for the weight initialisers. Sample sizes are large enough
    /// (10k) that the tolerances below are many standard errors wide, so these are stable.
    /// </summary>
    public class WeightInitialisationTests : CpuBase
    {
        static (float Mean, float StdDev) Stats(IMatrix<float> matrix)
        {
            float sum = 0, sumSq = 0;
            uint count = 0;
            for (uint i = 0; i < matrix.RowCount; i++)
                for (uint j = 0; j < matrix.ColumnCount; j++) {
                    sum += matrix[i, j];
                    sumSq += matrix[i, j] * matrix[i, j];
                    count++;
                }
            var mean = sum / count;
            return (mean, MathF.Sqrt(MathF.Max(0f, sumSq / count - mean * mean)));
        }

        static (float Mean, float StdDev) Stats(IVector<float> vector)
        {
            float sum = 0, sumSq = 0;
            for (uint i = 0; i < vector.Size; i++) {
                sum += vector[i];
                sumSq += vector[i] * vector[i];
            }
            var mean = sum / vector.Size;
            return (mean, MathF.Sqrt(MathF.Max(0f, sumSq / vector.Size - mean * mean)));
        }

        [Fact]
        public void GaussianSquareRootNDividesBySqrtFanIn()
        {
            var init = new Gaussian(_cpu, stdDev: 1f, varianceCalibration: GaussianVarianceCalibration.SquareRootN, varianceCount: GaussianVarianceCount.FanIn);
            var (mean, stdDev) = Stats(init.CreateWeight(100, 100));
            mean.Should().BeApproximately(0f, 0.015f);
            stdDev.Should().BeApproximately(1f / MathF.Sqrt(100), 0.01f);
        }

        [Fact]
        public void GaussianSquareRootNUsesFanOutAndFanInFanOut()
        {
            var fanOut = new Gaussian(_cpu, stdDev: 1f, varianceCalibration: GaussianVarianceCalibration.SquareRootN, varianceCount: GaussianVarianceCount.FanOut);
            Stats(fanOut.CreateWeight(100, 25)).StdDev.Should().BeApproximately(1f / MathF.Sqrt(25), 0.015f);

            var both = new Gaussian(_cpu, stdDev: 1f, varianceCalibration: GaussianVarianceCalibration.SquareRootN, varianceCount: GaussianVarianceCount.FanInFanOut);
            Stats(both.CreateWeight(100, 25)).StdDev.Should().BeApproximately(1f / MathF.Sqrt(125), 0.012f);
        }

        [Fact]
        public void GaussianSquareRoot2NScalesBySqrtTwoOverN()
        {
            var init = new Gaussian(_cpu, stdDev: 1f, varianceCalibration: GaussianVarianceCalibration.SquareRoot2N, varianceCount: GaussianVarianceCount.FanIn);
            Stats(init.CreateWeight(100, 100)).StdDev.Should().BeApproximately(MathF.Sqrt(2f / 100), 0.012f);
        }

        [Fact]
        public void GaussianNoneAppliesNoCalibration()
        {
            var init = new Gaussian(_cpu, stdDev: 0.5f, varianceCount: GaussianVarianceCount.None);
            var (mean, stdDev) = Stats(init.CreateWeight(100, 100));
            mean.Should().BeApproximately(0f, 0.01f);
            stdDev.Should().BeApproximately(0.5f, 0.02f);
        }

        [Fact]
        public void GaussianBiasIsZeroByDefaultAndRandomWhenRequested()
        {
            new Gaussian(_cpu).CreateBias(100).ToArray().Should().OnlyContain(v => v == 0f);
            var bias = new Gaussian(_cpu, zeroInitialBias: false, stdDev: 1f).CreateBias(1000);
            bias.ToArray().Should().Contain(v => v != 0f);
            Stats(bias).Mean.Should().BeApproximately(0f, 0.1f);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-1f)]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        public void GaussianRejectsInvalidStdDev(float stdDev)
        {
            Action act = () => new Gaussian(_cpu, stdDev: stdDev);
            act.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void GaussianRejectsInvalidEnums()
        {
            Action act = () => new Gaussian(_cpu, varianceCalibration: (GaussianVarianceCalibration)99);
            act.Should().Throw<ArgumentOutOfRangeException>();
            act = () => new Gaussian(_cpu, varianceCount: (GaussianVarianceCount)99);
            act.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void XavierWeightsAreSymmetricAndBounded()
        {
            const float parameter = 6f;
            var init = new Xavier(_cpu, parameter);
            var matrix = init.CreateWeight(100, 100);
            var bound = MathF.Sqrt(parameter / 200f);

            float min = float.PositiveInfinity, max = float.NegativeInfinity, sum = 0;
            for (uint i = 0; i < matrix.RowCount; i++)
                for (uint j = 0; j < matrix.ColumnCount; j++) {
                    min = MathF.Min(min, matrix[i, j]);
                    max = MathF.Max(max, matrix[i, j]);
                    sum += matrix[i, j];
                }

            max.Should().BeLessThanOrEqualTo(bound);
            min.Should().BeGreaterThanOrEqualTo(-bound);
            max.Should().BeGreaterThan(0f, "distribution must reach positive values");
            min.Should().BeLessThan(0f, "distribution must reach negative values (regression: was one-sided [0, bound))");
            (sum / 10_000f).Should().BeApproximately(0f, 0.01f);
        }

        [Fact]
        public void XavierBiasIsZeroByDefaultAndRandomWhenRequested()
        {
            new Xavier(_cpu).CreateBias(100).ToArray().Should().OnlyContain(v => v == 0f);

            var bias = new Xavier(_cpu, parameter: 6, zeroInitialBias: false).CreateBias(1000);
            var bound = 0.1f * MathF.Sqrt(6f);
            bias.ToArray().Should().Contain(v => v != 0f);
            bias.ToArray().Should().OnlyContain(v => MathF.Abs(v) <= bound);
            Stats(bias).Mean.Should().BeApproximately(0f, 0.15f);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-6f)]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        public void XavierRejectsInvalidParameter(float parameter)
        {
            Action act = () => new Xavier(_cpu, parameter);
            act.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void XavierRejectsEmptyWeightMatrix()
        {
            Action act = () => new Xavier(_cpu).CreateWeight(0, 5);
            act.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void XavierIsSafeUnderConcurrentUse()
        {
            var init = new Xavier(_cpu, zeroInitialBias: false);
            Parallel.For(0, 32, seed => {
                var matrix = init.CreateWeight((uint)(10 + seed), (uint)(10 + seed % 7));
                for (uint i = 0; i < matrix.RowCount; i++)
                    for (uint j = 0; j < matrix.ColumnCount; j++)
                        float.IsFinite(matrix[i, j]).Should().BeTrue();
                init.CreateBias(16).ToArray().Should().OnlyContain(v => float.IsFinite(v));
            });
        }

        [Fact]
        public void IdentityIsDiagonalWithZeroBias()
        {
            var init = new Identity(_cpu, 2.5f);
            var matrix = init.CreateWeight(3, 5);
            for (uint i = 0; i < 3; i++)
                for (uint j = 0; j < 5; j++)
                    matrix[i, j].Should().Be(i == j ? 2.5f : 0f);
            init.CreateBias(4).ToArray().Should().OnlyContain(v => v == 0f);
            Action act = () => new Identity(_cpu, float.NaN);
            act.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void ConstantFillsBiasAndWeights()
        {
            var init = new Constant(_cpu, biasValue: 0.25f, weightValue: 3f);
            init.CreateBias(3).ToArray().Should().Equal(0.25f, 0.25f, 0.25f);
            init.CreateWeight(2, 2).ToArray().Should().OnlyContain(v => v == 3f);
            Action act = () => new Constant(_cpu, weightValue: float.PositiveInfinity);
            act.Should().Throw<ArgumentOutOfRangeException>();
        }
        [Fact]
        public void XavierNormalHasExpectedStandardDeviation()
        {
            var init = new Xavier(_cpu, parameter: 6, normal: true);
            var (mean, stdDev) = Stats(init.CreateWeight(100, 100));
            mean.Should().BeApproximately(0f, 0.015f);
            stdDev.Should().BeApproximately(MathF.Sqrt(6f / 200f), 0.012f);
            // Normal samples are not clipped to the uniform bound.
            init.CreateWeight(100, 100).ToArray().Should().Contain(v => MathF.Abs(v) > MathF.Sqrt(6f / 200f));
        }

        [Fact]
        public void XavierNormalRandomBiasIsZeroMean()
        {
            var bias = new Xavier(_cpu, parameter: 6, zeroInitialBias: false, normal: true).CreateBias(1000);
            bias.ToArray().Should().Contain(v => v != 0f);
            Stats(bias).Mean.Should().BeApproximately(0f, 0.15f);
        }

        [Fact]
        public void HeNormalScalesBySqrtTwoOverFanIn()
        {
            var init = new He(_cpu, normal: true);
            Stats(init.CreateWeight(100, 25)).StdDev.Should().BeApproximately(MathF.Sqrt(2f / 100), 0.012f);
        }

        [Fact]
        public void HeUniformIsBoundedAndHasMatchingStdDev()
        {
            var init = new He(_cpu, normal: false);
            var matrix = init.CreateWeight(100, 100);
            var bound = MathF.Sqrt(6f / 100);
            matrix.ToArray().Should().OnlyContain(v => MathF.Abs(v) <= bound);
            Stats(matrix).StdDev.Should().BeApproximately(MathF.Sqrt(2f / 100), 0.012f);
        }

        [Fact]
        public void HeLeakReducesScale()
        {
            var plain = new He(_cpu, normal: true, leak: 0f);
            var leaky = new He(_cpu, normal: true, leak: 0.1f);
            var expected = MathF.Sqrt(2f / 100) / MathF.Sqrt(1f + 0.1f * 0.1f);
            Stats(leaky.CreateWeight(100, 100)).StdDev.Should().BeApproximately(expected, 0.012f);
            Stats(plain.CreateWeight(100, 100)).StdDev.Should().BeGreaterThan(Stats(leaky.CreateWeight(100, 100)).StdDev);
        }

        [Fact]
        public void HeRandomBiasIsSmall()
        {
            // Regression: a gain-scale bias (std ~1) destabilised convolutional training;
            // random biases must stay at the small 0.1 * gain scale.
            var bias = new He(_cpu, normal: true, zeroInitialBias: false).CreateBias(1000);
            bias.ToArray().Should().Contain(v => v != 0f);
            Stats(bias).StdDev.Should().BeApproximately(0.1f, 0.015f);
            Stats(bias).Mean.Should().BeApproximately(0f, 0.02f);
        }

        [Theory]
        [InlineData(-0.1f)]
        [InlineData(1f)]
        [InlineData(float.NaN)]
        public void HeRejectsInvalidLeak(float leak)
        {
            Action act = () => new He(_cpu, leak: leak);
            act.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void OrthogonalHasOrthonormalColumnsAndGain()
        {
            var init = new Orthogonal(_cpu, gain: 2f);
            var matrix = init.CreateWeight(8, 4);
            using var gram = matrix.TransposeThisAndMultiply(matrix);
            for (uint i = 0; i < 4; i++)
                for (uint j = 0; j < 4; j++)
                    gram[i, j].Should().BeApproximately(i == j ? 4f : 0f, 1e-4f, $"gain^2 * I expected at [{i},{j}]");
        }

        [Fact]
        public void OrthogonalWideMatrixHasOrthonormalRows()
        {
            var init = new Orthogonal(_cpu);
            var matrix = init.CreateWeight(3, 6);
            using var gram = matrix.Multiply(matrix.Transpose());
            for (uint i = 0; i < 3; i++)
                for (uint j = 0; j < 3; j++)
                    gram[i, j].Should().BeApproximately(i == j ? 1f : 0f, 1e-4f, $"I expected at [{i},{j}]");
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-1f)]
        [InlineData(float.NaN)]
        public void OrthogonalRejectsInvalidGain(float gain)
        {
            Action act = () => new Orthogonal(_cpu, gain: gain);
            act.Should().Throw<ArgumentOutOfRangeException>();
        }

    }
}
