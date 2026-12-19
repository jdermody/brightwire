using System;
using System.Collections.Generic;
using System.Linq;
using BrightData.Types;

namespace BrightData.Analysis
{
    /// <summary>
    /// Index based type analysis
    /// </summary>
    internal class IndexAnalyser(uint writeCount = Consts.MaxWriteCount) : IDataAnalyser<IHaveIndices>
    {
        readonly Dictionary<uint, uint> _indexFrequency = [];
        uint _min = uint.MaxValue, _max = uint.MinValue;
        ulong _total;

        public void Add(IHaveIndices obj)
        {
            foreach(var index in obj.Indices)
                Add(index);
        }

        public void Append(ReadOnlySpan<IHaveIndices> block)
        {
            foreach(ref readonly var item in block)
                Add(item);
        }

        void Add(uint index)
        {
            ++_total;
            if(index < _min)
                _min = index;
            if(index > _max)
                _max = index;

            if (_indexFrequency.TryGetValue(index, out var count))
                _indexFrequency[index] = count + 1;
            else
                _indexFrequency.Add(index, 1);
        }

        public void AddObject(object obj)
        {
            if (obj is IHaveIndices indexed)
                Add(indexed);
        }

        public void WriteTo(MetaData metadata)
        {
            metadata.Set(Consts.HasBeenAnalysed, true);
            // sentinel values cannot guard these writes - index zero is valid, so rely on
            // the total count of observed indices instead
            if (_total > 0) {
                metadata.Set(Consts.MinIndex, _min);
                metadata.Set(Consts.MaxIndex, _max);
            }

            metadata.Set(Consts.NumDistinct, (uint)_indexFrequency.Count);
            // frequencies are proportions of all observed indices, not of the distinct ones
            var total = (double) _total;
            foreach (var item in _indexFrequency.OrderByDescending(kv => kv.Value).Take((int)writeCount))
                metadata.Set($"{Consts.FrequencyPrefix}{item.Key}", item.Value / total);
        }
    }
}
