using System;
using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.UnitTests.Helper
{
    /// <summary>
    /// Deterministic, non-degenerate weight initialisation for gradient checks and other tests that need
    /// identical weights across node instances. Each CreateWeight call produces a distinct matrix (the call
    /// index participates in the pattern), so Wq/Wk/Wv/Wo differ from one another. An optional perturbation
    /// (call, row, col, delta) adds delta to exactly one element of exactly one matrix, enabling numeric
    /// weight-gradient checks by central difference.
    /// </summary>
    /// <remarks>
    /// The gradient-check harness builds a fresh node per evaluation, so the weight pattern must be a pure
    /// function of (rows, columns, call index) - any randomness would make numeric gradients meaningless.
    /// </remarks>
    internal sealed class DeterministicWeightInit : IWeightInitialisation
    {
        readonly LinearAlgebraProvider<float> _lap;
        readonly (int Call, uint Row, uint Col, float Delta)? _perturbation;
        int _calls;

        public DeterministicWeightInit(LinearAlgebraProvider<float> lap, (int Call, uint Row, uint Col, float Delta)? perturbation = null)
        {
            _lap = lap;
            _perturbation = perturbation;
        }

        public IVector<float> CreateBias(uint size) => _lap.CreateVector(size, _ => 0f);

        public IMatrix<float> CreateWeight(uint rows, uint columns)
        {
            var call = _calls++;
            return _lap.CreateMatrix(rows, columns, (i, j) =>
            {
                var value = 0.1f * MathF.Sin(0.7f * (i + 1) * (j + 2) + 1.3f * call + 0.5f);
                if (_perturbation is { } p && p.Call == call && p.Row == i && p.Col == j)
                    value += p.Delta;
                return value;
            });
        }
    }
}