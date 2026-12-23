using System;
using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.ExecutionGraph.WeightInitialisation
{
    /// <summary>
    /// Initialises weights randomly based on a gaussian distribution
    /// </summary>
    internal class Gaussian : IWeightInitialisation
    {
        readonly IContinuousDistribution<float> _distribution;
        readonly GaussianVarianceCalibration _varianceCalibration;
        readonly GaussianVarianceCount _varianceCount;
        readonly LinearAlgebraProvider<float> _lap;
        readonly bool _zeroBias;

        public Gaussian(
            LinearAlgebraProvider<float> lap,
            bool zeroInitialBias = true,
            float stdDev = 0.1f,
            GaussianVarianceCalibration varianceCalibration = GaussianVarianceCalibration.SquareRootN,
            GaussianVarianceCount varianceCount = GaussianVarianceCount.FanIn
        ) {
            ArgumentNullException.ThrowIfNull(lap);
            if (!float.IsFinite(stdDev) || stdDev <= 0f)
                throw new ArgumentOutOfRangeException(nameof(stdDev), stdDev, "Standard deviation must be finite and positive");
            if (!Enum.IsDefined(varianceCalibration))
                throw new ArgumentOutOfRangeException(nameof(varianceCalibration), varianceCalibration, "Unknown variance calibration");
            if (!Enum.IsDefined(varianceCount))
                throw new ArgumentOutOfRangeException(nameof(varianceCount), varianceCount, "Unknown variance count");
            _lap = lap;
            _zeroBias = zeroInitialBias;
            _varianceCalibration = varianceCalibration;
            _varianceCount = varianceCount;
            _distribution = _lap.Context.CreateNormalDistribution<float>(0, stdDev);
        }

        float GetBias()
        {
            return _zeroBias ? 0f : _distribution.Sample();
        }

        // Scale factor applied to a unit-stdDev sample, computed once per matrix shape rather than per element.
        float GetScale(uint inputSize, uint outputSize)
        {
            uint n = 0;
            if (_varianceCount is GaussianVarianceCount.FanIn or GaussianVarianceCount.FanInFanOut)
                n += inputSize;
            if (_varianceCount is GaussianVarianceCount.FanOut or GaussianVarianceCount.FanInFanOut)
                n += outputSize;

            if (n == 0 || _varianceCount == GaussianVarianceCount.None)
                return 1f;

            return _varianceCalibration switch {
                GaussianVarianceCalibration.SquareRootN => 1f / MathF.Sqrt(n),
                GaussianVarianceCalibration.SquareRoot2N => MathF.Sqrt(2.0f / n),
                _ => 1f // unreachable: the constructor validates the enum
            };
        }

        public IVector<float> CreateBias(uint size)
        {
            return _lap.CreateVector(size, _ => GetBias());
        }

        public IMatrix<float> CreateWeight(uint rows, uint columns)
        {
            var scale = GetScale(rows, columns);
            return _lap.CreateMatrix(rows, columns, (_, _) => _distribution.Sample() * scale);
        }
    }
}
