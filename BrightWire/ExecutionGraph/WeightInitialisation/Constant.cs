using System;
using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.ExecutionGraph.WeightInitialisation
{
    /// <summary>
    /// Initializes all weights to a constant
    /// </summary>
    internal class Constant : IWeightInitialisation
    {
        readonly LinearAlgebraProvider<float> _lap;
        readonly float _biasValue;
        readonly float _weightValue;

        public Constant(LinearAlgebraProvider<float> lap, float biasValue = 0f, float weightValue = 1f)
        {
            ArgumentNullException.ThrowIfNull(lap);
            if (!float.IsFinite(biasValue))
                throw new ArgumentOutOfRangeException(nameof(biasValue), biasValue, "Bias value must be finite");
            if (!float.IsFinite(weightValue))
                throw new ArgumentOutOfRangeException(nameof(weightValue), weightValue, "Weight value must be finite");
            _lap = lap;
            _biasValue = biasValue;
            _weightValue = weightValue;
        }

        public IVector<float> CreateBias(uint size)
        {
            return _lap.CreateVector(size, _biasValue);
        }

        public IMatrix<float> CreateWeight(uint rows, uint columns)
        {
            return _lap.CreateMatrix(rows, columns, (_, _) => _weightValue);
        }
    }
}
