using System;
using System.Collections.Generic;
using System.Linq;
using BrightData.Types;

namespace BrightData.Analysis
{
    /// <summary>
    /// Frequency analysis
    /// </summary>
    /// <typeparam name="T"></typeparam>
    internal class FrequencyAnalyser<T>(uint writeCount = Consts.MaxWriteCount) : IDataAnalyser<T>
        where T : notnull
    {
        readonly Dictionary<string, ulong> _valueCount = [];

        ulong _highestCount = 0;
        string? _mostFrequent = null;

        public uint NumDistinct => (uint)_valueCount.Count;
        public string? MostFrequent => _valueCount.Count > 0 ? _mostFrequent : null;
        public ulong Total { get; private set; } = 0;
        public virtual void Add(T obj) => AddString(obj.ToString());
        public IEnumerable<KeyValuePair<string, ulong>> ItemFrequency => _valueCount;

        protected void AddString(string? str)
        {
            if (str is null)
                return;

            var count = _valueCount.TryGetValue(str, out var existing) ? existing + 1 : 1UL;
            _valueCount[str] = count;
            ++Total;

            // a value must occur at least twice to be considered most frequent,
            // and ties are won by whichever value reaches the count first
            if (count > 1 && count > _highestCount) {
                _highestCount = count;
                _mostFrequent = str;
            }
        }

        public virtual void AddObject(object obj) => AddString(obj.ToString());

        public void Append(ReadOnlySpan<T> block)
        {
            foreach(ref readonly var item in block)
                Add(item);
        }

        public virtual void WriteTo(MetaData metadata)
        {
            metadata.Set(Consts.HasBeenAnalysed, true);
            metadata.Set(Consts.Total, Total);
            metadata.SetIfNotNull(Consts.MostFrequent, MostFrequent);
            metadata.Set(Consts.NumDistinct, NumDistinct);
            var total = (double)Total;
            foreach (var item in _valueCount.OrderByDescending(kv => kv.Value).Take((int)writeCount))
                metadata.Set($"{Consts.FrequencyPrefix}{item.Key}", item.Value / total);
        }
    }
}
