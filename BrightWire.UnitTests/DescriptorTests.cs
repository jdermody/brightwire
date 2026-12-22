using System;
using AwesomeAssertions;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.UnitTests.Helper;
using Xunit;

namespace BrightWire.UnitTests
{
    public class DescriptorTests : CpuBase
    {
        readonly GraphFactory _factory;

        public DescriptorTests()
        {
            _factory = new GraphFactory(_cpu);
        }

        [Theory]
        [InlineData(-0.1f)]
        [InlineData(1f)]
        [InlineData(1.5f)]
        public void InvalidMomentumThrows(float momentum)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _factory.Momentum(momentum));
            Assert.Throws<ArgumentOutOfRangeException>(() => _factory.NesterovMomentum(momentum));
        }

        [Theory]
        [InlineData(-0.1f)]
        [InlineData(1f)]
        [InlineData(1.5f)]
        public void InvalidDecayThrows(float decay)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _factory.RmsProp(decay));
            Assert.Throws<ArgumentOutOfRangeException>(() => _factory.Adam(decay, 0.99f));
            Assert.Throws<ArgumentOutOfRangeException>(() => _factory.Adam(0.9f, decay));
        }

        [Theory]
        [InlineData(-0.001f)]
        [InlineData(-1f)]
        public void InvalidLambdaThrows(float lambda)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _factory.L1(lambda));
            Assert.Throws<ArgumentOutOfRangeException>(() => _factory.L2(lambda));
        }

        [Fact]
        public void NaNParametersThrow()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _factory.Momentum(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => _factory.NesterovMomentum(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => _factory.RmsProp(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => _factory.Adam(float.NaN, 0.99f));
            Assert.Throws<ArgumentOutOfRangeException>(() => _factory.Adam(0.9f, float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => _factory.L1(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => _factory.L2(float.NaN));
        }

        [Fact]
        public void BoundaryParametersAreAccepted()
        {
            _factory.AdaGrad().Should().NotBeNull();
            _factory.Adam(0f, 0f).Should().NotBeNull();
            _factory.Adam(0.9f, 0.99f).Should().NotBeNull();
            _factory.Momentum(0f).Should().NotBeNull();
            _factory.NesterovMomentum(0.9999f).Should().NotBeNull();
            _factory.RmsProp(0f).Should().NotBeNull();
            _factory.L1(0f).Should().NotBeNull();
            _factory.L2(float.MaxValue).Should().NotBeNull();
        }

        [Fact]
        public void SgdDescriptorUpdatesSourceMatrix()
        {
            _factory.PushPropertySet(ps => {
                ps.TemplateGradientDescentDescriptor = null;
                ps.Use(_factory.GradientDescent.SimpleGradientDescent);
            });
            using var source = _cpu.CreateMatrix(1, 1, (r, c) => 0.5f);
            using var delta = _cpu.CreateMatrix(1, 1, (r, c) => 2f);
            var optimisation = _factory.CreateWeightUpdater(source);
            var context = new MockLearningContext { LearningRate = 0.25f };
            optimisation.Update(source, delta, context);
            // source = source * 1 + delta * learningRate = 0.5 + 2 * 0.25 = 1.0
            source[0, 0].Should().BeApproximately(1.0f, 1e-5f);
        }

        [Fact]
        public void L1AndL2RegularisationProduceDifferentResults()
        {
            // regression test: Regularisation.L2 must not use the L1 descriptor
            float ApplyRegularisation(ICreateGradientDescent descriptor)
            {
                _factory.PushPropertySet(ps => {
                    ps.TemplateGradientDescentDescriptor = null;
                    ps.Use(descriptor);
                });
                using var source = _cpu.CreateMatrix(1, 1, (r, c) => 2f);
                using var delta = _cpu.CreateMatrix(1, 1, (r, c) => 0f);
                var optimisation = _factory.CreateWeightUpdater(source);
                var context = new MockLearningContext { LearningRate = 1f };
                optimisation.Update(source, delta, context);
                return source[0, 0];
            }

            var l1 = ApplyRegularisation(_factory.Regularisation.L1);   // 2 - 0.1 = 1.9 (soft threshold)
            var l2 = ApplyRegularisation(_factory.Regularisation.L2);   // 2 * (1 - 0.5) = 1.0 (weight decay)
            l1.Should().BeApproximately(1.9f, 1e-4f);
            l2.Should().BeApproximately(1.0f, 1e-5f);
        }
    }
}