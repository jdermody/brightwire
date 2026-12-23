using System;
using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.ExecutionGraph.WeightInitialisation
{
    /// <summary>
    /// Identity matrix: https://arxiv.org/abs/1504.00941
    /// </summary>
    /// <remarks>
    /// Biases are deliberately always zero: randomising them would break the exact identity
    /// mapping this initialisation exists to provide.
    /// </remarks>
    internal class Identity : IWeightInitialisation
    {
        readonly LinearAlgebraProvider<float> _lap;
        readonly float _value;

        public Identity(LinearAlgebraProvider<float> lap, float value)
        {
            ArgumentNullException.ThrowIfNull(lap);
            if (!float.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value), value, "Identity value must be finite");
            _lap = lap;
            _value = value;
        }
        public IVector<float> CreateBias(uint size)
        {
            return _lap.CreateVector(size, true);
        }

        public IMatrix<float> CreateWeight(uint rows, uint columns)
        {
            return _lap.CreateMatrix(rows, columns, (x, y) => x == y ? _value : 0f);
        }
    }
}
