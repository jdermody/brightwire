using System.Collections.Generic;
using System.Linq;
using BrightData.DataTable.Rows;
using BrightWire.Models.TreeBased;

namespace BrightWire.TreeBased
{
    /// <summary>
    /// Classifies rows based on a previously trained model
    /// </summary>
    internal class RandomForestClassifier : IRowClassifier
    {
        readonly List<DecisionTreeClassifier> _forest;

        public RandomForestClassifier(RandomForest forest)
        {
            _forest = forest.Forest.Select(m => new DecisionTreeClassifier(m)).ToList();
        }

        public (string Label, float Weight)[] Classify(GenericTableRow row)
        {
            return [.. _forest
                .Select(t => t.Classify(row).Single())
                .GroupBy(d => d.Label)
                // every tree contributes a weight of 1, so the combined weight is the number of trees voting for the label
                .Select(g => (Label: g.Key, Weight: g.Sum(d => d.Weight)))
                .OrderByDescending(d => d.Weight)]
            ;
        }
    }
}
