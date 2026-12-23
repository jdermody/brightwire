using System;
using System.Collections.Generic;
using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.ExecutionGraph.WeightInitialisation
{
    /// <summary>
    /// Xavier (Glorot) weight initialisation
    /// http://andyljones.tumblr.com/post/110998971763/an-explanation-of-xavier-initialization
    /// </summary>
    /// <remarks>
    /// Uniform variant: weights are drawn from a symmetric uniform distribution on
    /// [-sqrt(parameter / (fanIn + fanOut)), +sqrt(parameter / (fanIn + fanOut))).
    /// Normal variant: weights are drawn from Normal(0, sqrt(parameter / (fanIn + fanOut))).
    /// Biases are zero by default; when random biases are requested they are drawn from the
    /// matching fan-independent distribution at a deliberately small scale (0.1 * sqrt(parameter))
    /// - a full sqrt(parameter)-scale bias dominates the pre-activation and destabilises training,
    /// since <see cref="CreateBias"/> has no fan-in/fan-out information.
    /// </remarks>
    internal class Xavier : IWeightInitialisation
    {
        readonly LinearAlgebraProvider<float> _lap;
        readonly float _parameter;
        readonly bool _zeroBias;
        readonly bool _normal;
        readonly object _gate = new();
        readonly Dictionary<(uint, uint), IContinuousDistribution<float>> _distributionTable = [];
        IContinuousDistribution<float>? _biasDistribution;

        public Xavier(LinearAlgebraProvider<float> lap, float parameter = 6, bool zeroInitialBias = true, bool normal = false)
        {
            ArgumentNullException.ThrowIfNull(lap);
            if (!float.IsFinite(parameter) || parameter <= 0f)
                throw new ArgumentOutOfRangeException(nameof(parameter), parameter, "Xavier parameter must be finite and positive");
            _lap = lap;
            _parameter = parameter;
            _zeroBias = zeroInitialBias;
            _normal = normal;
        }

        public IVector<float> CreateBias(uint size)
        {
            if (_zeroBias)
                return _lap.CreateVector(size, true);
            return _lap.CreateVector(size, _ => SampleBias());
        }

        float SampleBias()
        {
            // Lock: the underlying context Random is not thread-safe, and CreateVector may
            // invoke the initialiser in parallel.
            lock (_gate) {
                _biasDistribution ??= _normal
                    ? _lap.Context.CreateNormalDistribution<float>(0, 0.1f * MathF.Sqrt(_parameter))
                    : _lap.Context.CreateContinuousDistribution<float>(
                        -0.1f * MathF.Sqrt(_parameter), 0.1f * MathF.Sqrt(_parameter));
                return _biasDistribution.Sample();
            }
        }

        public IMatrix<float> CreateWeight(uint rows, uint columns)
        {
            if (rows == 0 || columns == 0)
                throw new ArgumentOutOfRangeException(nameof(rows), "Weight matrix dimensions must be positive");
            return _lap.CreateMatrix(rows, columns, (_, _) => SampleWeight(rows, columns));
        }

        float SampleWeight(uint inputSize, uint outputSize)
        {
            // Lock: guards both the lazily-built distribution cache and sampling itself,
            // since CreateMatrix may invoke the initialiser in parallel.
            lock (_gate) {
                var key = (inputSize, outputSize);
                if (!_distributionTable.TryGetValue(key, out var distribution)) {
                    var scale = MathF.Sqrt(_parameter / (inputSize + outputSize));
                    distribution = _normal
                        ? _lap.Context.CreateNormalDistribution<float>(0, scale)
                        : _lap.Context.CreateContinuousDistribution<float>(-scale, scale);
                    _distributionTable.Add(key, distribution);
                }
                return distribution.Sample();
            }
        }
    }
}
