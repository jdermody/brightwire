using System;
using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.ExecutionGraph.WeightInitialisation
{
    /// <summary>
    /// Orthogonal weight initialisation: a random Gaussian matrix is orthonormalised via QR
    /// decomposition and scaled by the gain. Preserves gradient norms, which makes it the
    /// preferred scheme for recurrent and attention weights.
    /// https://arxiv.org/abs/1606.07496
    /// </summary>
    /// <remarks>
    /// The resulting matrix has orthonormal columns when rows &gt;= columns and orthonormal rows
    /// when rows &lt; columns (via the QR decomposition of the transpose).
    /// Biases are zero by default; when random biases are requested they are drawn from
    /// Normal(0, gain).
    /// </remarks>
    internal class Orthogonal : IWeightInitialisation
    {
        readonly LinearAlgebraProvider<float> _lap;
        readonly float _gain;
        readonly bool _zeroBias;
        readonly IContinuousDistribution<float> _distribution;
        readonly object _gate = new();

        public Orthogonal(LinearAlgebraProvider<float> lap, float gain = 1f, bool zeroInitialBias = true)
        {
            ArgumentNullException.ThrowIfNull(lap);
            if (!float.IsFinite(gain) || gain <= 0f)
                throw new ArgumentOutOfRangeException(nameof(gain), gain, "Gain must be finite and positive");
            _lap = lap;
            _gain = gain;
            _zeroBias = zeroInitialBias;
            _distribution = _lap.Context.CreateNormalDistribution<float>(0, 1f);
        }

        public IVector<float> CreateBias(uint size)
        {
            if (_zeroBias)
                return _lap.CreateVector(size, true);
            return _lap.CreateVector(size, _ => SampleBias());
        }

        float SampleBias()
        {
            lock (_gate)
                return _distribution.Sample() * _gain;
        }

        public IMatrix<float> CreateWeight(uint rows, uint columns)
        {
            if (rows == 0 || columns == 0)
                throw new ArgumentOutOfRangeException(nameof(rows), "Weight matrix dimensions must be positive");
            // Lock: sampling and the provider's QR call are not thread-safe.
            lock (_gate) {
                using var random = _lap.CreateMatrix(rows, columns, (_, _) => _distribution.Sample());
                if (rows >= columns) {
                    var (q, _) = random.Qr();
                    q.MultiplyInPlace(_gain);
                    return q;
                }
                // Wide matrix: thin QR of the transpose yields Q (n x m) with orthonormal
                // columns; transposing it gives m x n with orthonormal rows.
                using var transposed = random.Transpose();
                var (qt, _) = transposed.Qr();
                var ret = qt.Transpose();
                ret.MultiplyInPlace(_gain);
                qt.Dispose();
                return ret;
            }
        }
    }
}
