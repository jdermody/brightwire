using System;
using System.Collections.Generic;
using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.ExecutionGraph.WeightInitialisation
{
    /// <summary>
    /// He (Kaiming) weight initialisation, for rectified activations (ReLU, LeakyReLU, GELU)
    /// https://arxiv.org/abs/1502.01852
    /// </summary>
    /// <remarks>
    /// Normal variant: Normal(0, gain * sqrt(2 / fanIn)). Uniform variant: Uniform(-b, b) with
    /// b = gain * sqrt(6 / fanIn). The gain is 1 / sqrt(1 + leak^2), so pass the activation's
    /// negative slope as leak (0 for plain ReLU/GELU).
    /// Biases are zero by default; when random biases are requested they are drawn from the
    /// matching fan-independent distribution at a deliberately small scale (std 0.1 * gain,
    /// uniform bound 0.1 * gain * sqrt(3)) - a full gain-scale bias dominates the pre-activation
    /// and destabilises training, unlike the modest bias scale used by the Gaussian initialiser.
    /// </remarks>
    internal class He : IWeightInitialisation
    {
        readonly LinearAlgebraProvider<float> _lap;
        readonly bool _zeroBias;
        readonly bool _normal;
        readonly float _gain;
        readonly object _gate = new();
        readonly Dictionary<uint, IContinuousDistribution<float>> _distributionTable = [];
        IContinuousDistribution<float>? _biasDistribution;

        public He(LinearAlgebraProvider<float> lap, bool normal = true, float leak = 0f, bool zeroInitialBias = true)
        {
            ArgumentNullException.ThrowIfNull(lap);
            if (!float.IsFinite(leak) || leak < 0f || leak >= 1f)
                throw new ArgumentOutOfRangeException(nameof(leak), leak, "Leak (negative slope) must be finite and in [0, 1)");
            _lap = lap;
            _normal = normal;
            _zeroBias = zeroInitialBias;
            _gain = 1f / MathF.Sqrt(1f + leak * leak);
        }

        public IVector<float> CreateBias(uint size)
        {
            if (_zeroBias)
                return _lap.CreateVector(size, true);
            return _lap.CreateVector(size, _ => SampleBias());
        }

        float SampleBias()
        {
            lock (_gate) {
                _biasDistribution ??= _normal
                    ? _lap.Context.CreateNormalDistribution<float>(0, _gain * 0.1f)
                    : _lap.Context.CreateContinuousDistribution<float>(-_gain * 0.1f * MathF.Sqrt(3f), _gain * 0.1f * MathF.Sqrt(3f));
                return _biasDistribution.Sample();
            }
        }

        public IMatrix<float> CreateWeight(uint rows, uint columns)
        {
            if (rows == 0 || columns == 0)
                throw new ArgumentOutOfRangeException(nameof(rows), "Weight matrix dimensions must be positive");
            return _lap.CreateMatrix(rows, columns, (_, _) => SampleWeight(rows));
        }

        float SampleWeight(uint fanIn)
        {
            lock (_gate) {
                if (!_distributionTable.TryGetValue(fanIn, out var distribution)) {
                    var scale = _gain * MathF.Sqrt(2f / fanIn);
                    distribution = _normal
                        ? _lap.Context.CreateNormalDistribution<float>(0, scale)
                        : _lap.Context.CreateContinuousDistribution<float>(-scale * MathF.Sqrt(3f), scale * MathF.Sqrt(3f));
                    _distributionTable.Add(fanIn, distribution);
                }
                return distribution.Sample();
            }
        }
    }
}
