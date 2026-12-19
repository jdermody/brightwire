using System;
using System.Collections.Generic;
using System.Globalization;
using BrightData.Types;

namespace BrightData.Analysis.Readers
{
    /// <summary>
    /// Dictionary that holds category string indices
    /// </summary>
    public class DictionaryValues
    {
        readonly Dictionary<int, string> _table;

        internal DictionaryValues(MetaData metaData)
        {
            var len = Consts.CategoryPrefix.Length;
            _table = [];
            foreach (var key in metaData.GetStringsWithPrefix(Consts.CategoryPrefix)) {
                // map each category index to its value directly, so that sparse or
                // non-contiguous indices still resolve correctly
                var index = Int32.Parse(key[len..], CultureInfo.InvariantCulture);
                _table[index] = metaData.Get(key, "");
            }
        }

        /// <summary>
        /// Gets the string associated with a category index
        /// </summary>
        /// <param name="categoryIndex"></param>
        /// <returns></returns>
        /// <exception cref="ArgumentOutOfRangeException">No category exists for the given index</exception>
        public string GetValue(int categoryIndex) =>
            _table.TryGetValue(categoryIndex, out var value)
                ? value
                : throw new ArgumentOutOfRangeException(nameof(categoryIndex), $"No category found for index {categoryIndex}");
    }
}
