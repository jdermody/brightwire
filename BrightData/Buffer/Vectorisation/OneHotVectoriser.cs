using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BrightData.Types;

namespace BrightData.Buffer.Vectorisation
{
    /// <summary>
    /// One hot encoding vectorisation
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="maxSize"></param>
    internal class OneHotVectoriser<T>(uint maxSize) : VectorisationBase<T>(maxSize)
        where T : notnull
    {
        protected readonly Dictionary<string, uint> _table = [];

        protected override void Vectorise(in T item, Span<float> buffer)
        {
            var str = item.ToString() ?? string.Empty;
            if (!_table.TryGetValue(str, out var index))
            {
                // Check bounds before mutating the table so a rejected category cannot poison it
                index = (uint)_table.Count;
                if (index >= buffer.Length)
                    throw new ArgumentException("Expected max size of vectorisation to be able to handle all possible values", nameof(buffer));
                _table.Add(str, index);
            }
            buffer[(int)index] = 1f;
        }

        public override string? ReverseVectorise(uint index) => _table.Where(x => x.Value == index).Select(x => x.Key).FirstOrDefault();

        public override VectorisationType Type => VectorisationType.OneHot;

        public override void WriteTo(MetaData metaData)
        {
            metaData.SetIsOneHot(true);
            foreach (var item in _table.OrderBy(d => d.Value))
                metaData.Set(Consts.CategoryPrefix + item.Value, item.Key);
        }

        public override void ReadFrom(MetaData metaData)
        {
            var len = Consts.CategoryPrefix.Length;
            foreach (var key in metaData.GetStringsWithPrefix(Consts.CategoryPrefix))
            {
                // keys follow the Category:{index} convention (see DictionaryValues) with
                // WriteTo persisting the category name as the value
                var index = Int32.Parse(key[len..], CultureInfo.InvariantCulture);
                _table[metaData.Get(key) as string ?? key[len..]] = (uint)index;
            }
        }
    }
}
