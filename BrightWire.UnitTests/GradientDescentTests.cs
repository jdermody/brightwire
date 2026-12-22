using System.IO;
using System.Text;
using AwesomeAssertions;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.GradientDescent;
using BrightWire.Helper;
using BrightWire.UnitTests.Helper;
using Xunit;

namespace BrightWire.UnitTests
{
    public class GradientDescentTests : CpuBase
    {
        readonly GraphFactory _factory;

        public GradientDescentTests()
        {
            _factory = new GraphFactory(_cpu);
        }

        [Fact]
        public void MomentumDecaysVelocityBuffer()
        {
            // heavy-ball momentum: v_t = mu * v_{t-1} + delta; source += lr * v_t
            // with mu = 0.5, delta = 1, lr = 1: v = 1, 1.5, 1.75 => source = 1, 2.5, 4.25
            _factory.PushPropertySet(ps => ps.Use(_factory.Momentum(0.5f)));
            using var source = _cpu.CreateMatrix(1, 1, (r, c) => 0f);
            using var delta = _cpu.CreateMatrix(1, 1, (r, c) => 1f);
            var optimisation = _factory.CreateWeightUpdater(source);
            var context = new MockLearningContext { LearningRate = 1f };

            optimisation.Update(source, delta, context);
            source[0, 0].Should().BeApproximately(1.0f, 1e-5f);
            optimisation.Update(source, delta, context);
            source[0, 0].Should().BeApproximately(2.5f, 1e-5f);
            optimisation.Update(source, delta, context);
            source[0, 0].Should().BeApproximately(4.25f, 1e-5f);
        }

        [Fact]
        public void NesterovMomentumAppliesLookahead()
        {
            // nesterov momentum: v_t = mu * v_{t-1} + delta; lookahead = delta + mu * v_t; source += lr * lookahead
            // with mu = 0.5, delta = 1, lr = 1: lookahead = 1.5, 1.75, 1.875 => source = 1.5, 3.25, 5.125
            _factory.PushPropertySet(ps => ps.Use(_factory.NesterovMomentum(0.5f)));
            using var source = _cpu.CreateMatrix(1, 1, (r, c) => 0f);
            using var delta = _cpu.CreateMatrix(1, 1, (r, c) => 1f);
            var optimisation = _factory.CreateWeightUpdater(source);
            var context = new MockLearningContext { LearningRate = 1f };

            optimisation.Update(source, delta, context);
            source[0, 0].Should().BeApproximately(1.5f, 1e-5f);
            optimisation.Update(source, delta, context);
            source[0, 0].Should().BeApproximately(3.25f, 1e-5f);
            optimisation.Update(source, delta, context);
            source[0, 0].Should().BeApproximately(5.125f, 1e-5f);
        }

        [Fact]
        public void AdamBiasCorrectionUsesStepCount()
        {
            // Adam with per-step bias correction: delta = 1 then 0, lr = 1, beta1 = 0.9, beta2 = 0.99
            // step 1: mb = vb = 1 => source = 1; step 2: mb = 0.09/0.19, vb = 0.0099/0.0199 => source ~= 1.6716
            _factory.PushPropertySet(ps => ps.Use(_factory.Adam(0.9f, 0.99f)));
            using var source = _cpu.CreateMatrix(1, 1, (r, c) => 0f);
            using var ones = _cpu.CreateMatrix(1, 1, (r, c) => 1f);
            using var zeros = _cpu.CreateMatrix(1, 1, (r, c) => 0f);
            var optimisation = _factory.CreateWeightUpdater(source);
            var context = new MockLearningContext { LearningRate = 1f };

            optimisation.Update(source, ones, context);
            source[0, 0].Should().BeApproximately(1.0f, 1e-2f);
            optimisation.Update(source, zeros, context);
            source[0, 0].Should().BeApproximately(1.6716f, 1e-2f);
        }

        [Fact]
        public void AdamEpochFallbackIsClampedAtOne()
        {
            // legacy epoch-based bias correction with CurrentEpoch = 0 must clamp t to 1 instead of dividing by zero
            // step 2 with t = 1: mb = 0.09/0.1 = 0.9, vb = 0.0099/0.01 = 0.99 => source ~= 1.9045
            _factory.PushPropertySet(ps => ps.Use(_factory.Adam(0.9f, 0.99f, false)));
            using var source = _cpu.CreateMatrix(1, 1, (r, c) => 0f);
            using var ones = _cpu.CreateMatrix(1, 1, (r, c) => 1f);
            using var zeros = _cpu.CreateMatrix(1, 1, (r, c) => 0f);
            var optimisation = _factory.CreateWeightUpdater(source);
            var context = new MockLearningContext { LearningRate = 1f };

            optimisation.Update(source, ones, context);
            source[0, 0].Should().BeApproximately(1.0f, 1e-2f);
            optimisation.Update(source, zeros, context);
            source[0, 0].Should().BeApproximately(1.9045f, 1e-2f);
        }

        [Fact]
        public void AdamRoundTripsThePreStepCountWireFormat()
        {
            // the Adam binary format must remain byte-identical with graphs saved before the bias
            // correction counter was introduced: 'useStepCount' is configuration (supplied by the
            // descriptor), not trained state, so it must NOT appear on the stream. Deserialising a
            // stream written here (with no trailing bool) must consume the stream exactly.
            _factory.PushPropertySet(ps => ps.Use(_factory.Adam(0.9f, 0.99f, false)));
            using var template = _cpu.CreateMatrix(2, 3, (r, c) => 0f);
            var optimisation = _factory.CreateWeightUpdater(template);
            optimisation.Should().BeOfType<Adam>();

            byte[] bytes;
            using (var temp = new MemoryStream()) {
                using (var writer = new BinaryWriter(temp, Encoding.UTF8, true)) {
                    writer.Write(TypeLoader.GetTypeName(optimisation));
                    optimisation.WriteTo(writer);
                }
                bytes = temp.ToArray();
            }

            using var stream = new MemoryStream(bytes);
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            var restored = _factory.CreateGradientDescentOptimisation(reader);
            try {
                restored.Should().BeOfType<Adam>();
                // an untrimmed hidden field (e.g. the removed bool) would leave the position short of the end
                ((long)stream.Position).Should().Be(bytes.Length);
            }
            finally {
                restored.Dispose();
            }
        }

        [Fact]
        public void ZeroGradientDoesNotPoisonWeights()
        {
            // a zero delta on a cold cache used to produce 0/0 = NaN; epsilon keeps the denominator non-zero
            using var source = _cpu.CreateMatrix(1, 1, (r, c) => 0f);
            using var zeros = _cpu.CreateMatrix(1, 1, (r, c) => 0f);
            var context = new MockLearningContext { LearningRate = 1f };

            foreach (var descriptor in new ICreateTemplateBasedGradientDescent[] { _factory.AdaGrad(), _factory.RmsProp(0.9f), _factory.Adam() }) {
                _factory.PushPropertySet(ps => ps.Use(descriptor));
                source[0, 0] = 0f;
                var optimisation = _factory.CreateWeightUpdater(source);
                optimisation.Update(source, zeros, context);
                source[0, 0].Should().BeApproximately(0f, 1e-6f);
            }
        }

        [Fact]
        public void L2DecayCoefficientIsClampedAtZero()
        {
            // lr * lambda = 2 would make the decay coefficient -1 without clamping (source would become -2)
            _factory.PushPropertySet(ps => {
                ps.TemplateGradientDescentDescriptor = null;
                ps.Use(_factory.L2(2f));
            });
            using var source = _cpu.CreateMatrix(1, 1, (r, c) => 2f);
            using var zeros = _cpu.CreateMatrix(1, 1, (r, c) => 0f);
            var optimisation = _factory.CreateWeightUpdater(source);
            var context = new MockLearningContext { LearningRate = 1f };

            optimisation.Update(source, zeros, context);
            source[0, 0].Should().BeApproximately(0f, 1e-6f);
        }
    }
}