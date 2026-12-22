using System;
using System.IO;
using System.Linq;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Node;
using BrightWire.ExecutionGraph.Node.Layer;
using BrightWire.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Tests for the layer normalisation node: identity initialisation, per-row zero-mean/unit-variance
    /// output, numeric input-gradient checks via <see cref="GradientCheck"/>, numeric gain/bias weight-gradient
    /// checks against central differences, and a serialisation round-trip.
    /// </summary>
    public class LayerNormTests : CpuBase
    {
        readonly GraphFactory _factory;

        public LayerNormTests() => _factory = new GraphFactory(_cpu);

        // Modest-scale inputs keep the normalisation well-conditioned so numeric gradients are meaningful
        static IMatrix<float> CreateInput(LinearAlgebraProvider<float> lap, uint rows = 4, uint dModel = 8) =>
            lap.CreateMatrix(rows, dModel, (i, j) => 0.05f * (i + 1) * (j + 2));

        static float Sum(IMatrix<float> matrix)
        {
            float sum = 0;
            for (uint i = 0; i < matrix.RowCount; i++)
                for (uint j = 0; j < matrix.ColumnCount; j++)
                    sum += matrix[i, j];
            return sum;
        }

        LayerNorm CreateNode(uint dModel = 8) =>
            new LayerNorm(_cpu, dModel, _factory.CreateWeightUpdater, "ln");

        IMatrix<float> Forward(NodeBase node, IMatrix<float> input)
        {
            var context = new TestingContext(_cpu);
            node.Forward(input.AsGraphData(), context);
            return context.Forward[0].Item1.Data.GetMatrix();
        }

        /// <summary>
        /// Runs forward then backward with an all-ones error signal (loss = sum of outputs) and returns the
        /// gain/bias gradients recorded via AddError, keyed by error type. The caller owns the matrices.
        /// </summary>
        (IMatrix<float> Gain, IMatrix<float> Bias) AnalyticWeightGradients(NodeBase node, IMatrix<float> input)
        {
            var context = new TestingContext(_cpu);
            node.Forward(input.AsGraphData(), context);
            var (history, backProp) = context.Forward[0];
            var output = history.Data.GetMatrix();
            var ones = _cpu.CreateMatrix(output.RowCount, output.ColumnCount, (_, _) => 1f);
            backProp.Backward(ones.AsGraphData(), context, [node]).First();

            IMatrix<float>? gain = null, bias = null;
            foreach (var (errorType, error) in ((MockLearningContext)context.LearningContext).Errors) {
                if (errorType == NodeErrorType.Weight)
                    gain = (IMatrix<float>)error;
                else if (errorType == NodeErrorType.Bias)
                    bias = (IMatrix<float>)error;
            }
            gain.Should().NotBeNull("backprop must emit a gain (Weight) gradient");
            bias.Should().NotBeNull("backprop must emit a bias (Bias) gradient");
            return (gain, bias);
        }

        [Fact]
        public void ForwardProducesFiniteOutputOfExpectedShape()
        {
            const uint rows = 5, dModel = 8;
            var input = CreateInput(_cpu, rows, dModel);
            var output = Forward(CreateNode(dModel), input);

            output.RowCount.Should().Be(rows);
            output.ColumnCount.Should().Be(dModel);
            for (uint i = 0; i < rows; i++)
                for (uint j = 0; j < dModel; j++)
                    float.IsFinite(output[i, j]).Should().BeTrue($"output[{i},{j}] must be finite");
        }

        [Fact]
        public void IdentityInitialisationYieldsZeroMeanUnitVarianceRows()
        {
            const uint rows = 6, dModel = 8;
            var input = CreateInput(_cpu, rows, dModel);
            var output = Forward(CreateNode(dModel), input);

            // With gain = 1 and bias = 0 the output is exactly the per-row normalised input, so each row
            // must have (population) mean ~0 and variance ~1.
            for (uint i = 0; i < rows; i++) {
                float mean = 0f, varSum = 0f;
                for (uint j = 0; j < dModel; j++) {
                    mean += output[i, j];
                    varSum += output[i, j] * output[i, j];
                }
                mean /= dModel;
                var variance = varSum / dModel - mean * mean;

                mean.Should().BeApproximately(0f, 1e-4f, $"row {i} mean must be ~0 with identity gain/bias");
                variance.Should().BeApproximately(1f, 1e-3f, $"row {i} variance must be ~1 with identity gain/bias");
            }
        }

        [Fact]
        public void InputGradientMatchesNumerical()
        {
            var input = CreateInput(_cpu, 4, 8);
            GradientCheck.AssertMatchesNumerical(_cpu, () => CreateNode(8), input);
        }

        [Fact]
        public void GainAndBiasGradientsMatchNumerical()
        {
            const uint rows = 3, d = 4;
            var input = CreateInput(_cpu, rows, d);

            float[] gain = { 1f, 1.5f, 0.5f, 1f };
            float[] bias = { 0f, 0.25f, -0.5f, 0.1f };

            LayerNorm BuildExplicit(float[] g, float[] b) => new LayerNormWithParams(_cpu, d, g, b, _factory.CreateWeightUpdater, "ln");

            var node = BuildExplicit(gain, bias);
            var (analyticGain, analyticBias) = AnalyticWeightGradients(node, input);

            float Numeric(int call, uint col, float eps = 1e-2f)
            {
                float Loss(float delta)
                {
                    var gg = gain.Select((v, j) => (j == (int)col) ? v + delta : v).ToArray();
                    var bb = bias.Select((v, j) => (j == (int)col) ? v + delta : v).ToArray();
                    var (g, b) = call == 0 ? (gg, (float[])bias.Clone()) : ((float[])gain.Clone(), bb);
                    return Sum(Forward(BuildExplicit(g, b), input));
                }
                return (Loss(eps) - Loss(-eps)) / (2 * eps);
            }

            for (uint j = 0; j < d; j++) {
                var numericGain = Numeric(0, j);
                var numericBias = Numeric(1, j);
                analyticGain[0, j].Should().BeApproximately(numericGain, 1e-2f, $"analytic dGain[{j}] must match the numeric gradient");
                analyticBias[0, j].Should().BeApproximately(numericBias, 1e-2f, $"analytic dBias[{j}] must match the numeric gradient");
            }
        }

        [Fact]
        public void SerialisationRoundTripPreservesGainAndBias()
        {
            const uint rows = 3, dModel = 8;
            var input = CreateInput(_cpu, rows, dModel);
            var node = CreateNode(dModel);
            var original = Forward(node, input);

            var model = node.SerialiseTo(null, null, null);
            model.Description.Should().Be("LN");

            var restored = (LayerNorm)_factory.Create(model);
            var output = Forward(restored, input);
            for (uint i = 0; i < rows; i++)
                for (uint j = 0; j < dModel; j++)
                    output[i, j].Should().BeApproximately(original[i, j], 1e-5f, $"restored output[{i},{j}] must match the original");
        }

        /// <summary>
        /// A LayerNorm with explicitly supplied gain/bias values, for weight-gradient tests that need
        /// non-identity parameters.
        /// </summary>
        sealed class LayerNormWithParams : LayerNorm
        {
            public LayerNormWithParams(
                LinearAlgebraProvider<float> lap,
                uint dModel,
                float[] gain,
                float[] bias,
                Func<IMatrix<float>, IGradientDescentOptimisation> updater,
                string? name)
                : base(lap, dModel, updater, name)
            {
                for (uint j = 0; j < dModel; j++) {
                    Gain[0, j] = gain[j];
                    Bias[0, j] = bias[j];
                }
            }
        }
    }
}
