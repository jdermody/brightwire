using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BrightData;
using BrightWire.Models.TreeBased;

namespace BrightWire.TreeBased.Training
{
    /// <summary>
    /// Random forest classifier
    /// https://en.wikipedia.org/wiki/Random_forest
    /// </summary>
    internal static class RandomForestTrainer
    {
        public static async Task<RandomForest> Train(IDataTable table, uint b = 100, uint? baggedRowCount = null, DecisionTreeTrainer.Config? config = null)
        {
            // work on a copy so that deriving the default feature bag count cannot mutate the caller's config
            var treeConfig = new DecisionTreeTrainer.Config
            {
                FeatureBagCount = config?.FeatureBagCount,
                MinDataPerNode = config?.MinDataPerNode,
                MaxDepth = config?.MaxDepth,
                MinInformationGain = config?.MinInformationGain,
                MaxAttributes = config?.MaxAttributes
            };

            // set the feature bag count as the square root of the total number of features
            if (!treeConfig.FeatureBagCount.HasValue) {
                var targetColumnIndex = table.GetTargetColumnOrThrow();
                var columnAnalysis = await table.GetColumnAnalysis();
                // the target column holds the labels rather than features, so it is excluded from the count
                var numValues = columnAnalysis
                    .Where((metaData, index) => (uint)index != targetColumnIndex)
                    .Sum(c => c.GetColumnType().IsNumeric() ? 1 : c.GetNumDistinct());
                treeConfig.FeatureBagCount = Convert.ToUInt32(Math.Round(Math.Sqrt(numValues)));
            }

            // repeatedly train a decision tree
            var ret = new List<DecisionTree>();
            for(uint i = 0; i < b; i++) {
                var baggedTree = await table.Bag(null, baggedRowCount ?? table.RowCount);
                ret.Add(DecisionTreeTrainer.Train(baggedTree, treeConfig));
            }

            return new RandomForest {
                Forest = [.. ret]
            };
        }
    }
}
