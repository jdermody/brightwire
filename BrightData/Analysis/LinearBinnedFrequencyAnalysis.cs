using System;
using System.Collections.Generic;
using System.Numerics;

namespace BrightData.Analysis
{
    /// <summary>
    /// Binned frequency analysis
    /// </summary>
    internal class LinearBinnedFrequencyAnalysis<T>(T min, T max, uint numBins)
        where T : unmanaged, INumber<T>, IBinaryFloatingPointIeee754<T>
    {
        // guard against degenerate configurations, which would otherwise produce a zero
        // or negative step and break bin assignment
        readonly T _step = max > min && numBins > 0 ? (max - min) / T.CreateTruncating(numBins) : T.One;
        readonly ulong[] _bins = numBins > 0 ? new ulong[numBins] : [];
        ulong _belowRange = 0, _aboveRange = 0;

        public void Add(T val)
        {
            if (T.IsNaN(val))
                return;

            if (val < min)
                _belowRange++;
            else if (val > max)
                _aboveRange++;
            else if (_bins.Length > 0) {
                // truncate rather than round, so that a value is placed in the bin whose
                // range actually contains it
                var binIndex = Convert.ToInt32(T.Floor((val - min) / _step));
                if (binIndex >= _bins.Length)
                    binIndex = _bins.Length - 1;
                else if (binIndex < 0)
                    binIndex = 0;
                _bins[binIndex]++;
            }
        }

        public IEnumerable<(T Start, T End, ulong Count)> ContinuousFrequency
        {
            get 
            {
                if (_belowRange > 0)
                    yield return (T.NegativeInfinity, min, _belowRange);
                var index = 0;
                foreach (var c in _bins) {
                    var val = T.CreateTruncating(index);
                    yield return (
                        min + (val * _step),
                        min + (val + T.One) * _step,
                        c
                    );
                    ++index;
                }
                if(_aboveRange > 0)
                    yield return (max, T.PositiveInfinity, _aboveRange);
            }
        }
    }
}
