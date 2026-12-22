using System;
using System.Linq;
using BrightData.DataTable.Rows;
using BrightWire.Models.TreeBased;

namespace BrightWire.TreeBased
{
    /// <summary>
    /// Classifies rows based on a previously trained model
    /// </summary>
    /// <remarks>
    /// Numeric splits route values below the threshold to the "below" child and values at or above
    /// the threshold to the "above" child; categorical splits match the row's string value against
    /// each child's <see cref="DecisionTree.Node.MatchLabel"/>. A row whose category was never seen
    /// during training is classified by the node where the lookup failed - typically the majority
    /// class of the training rows at that node.
    /// </remarks>
    internal class DecisionTreeClassifier(DecisionTree tree) : IRowClassifier
    {
        public (string Label, float Weight)[] Classify(GenericTableRow row)
        {
            var node = tree.Root;
            while (node.ColumnIndex.HasValue) {
                string findChild;
                if (node.Split.HasValue) {
                    // the trainer reads continuous values as double, so classification must too -
                    // reading them as float could route rows near a threshold differently
                    var val = row.Get<double>(node.ColumnIndex.Value);
                    findChild = val < node.Split.Value ? DecisionTree.LabelBelow : DecisionTree.LabelAbove;
                } else {
                    findChild = row.Get<string>(node.ColumnIndex.Value);
                }

                var child = node.Children?.FirstOrDefault(c => c.MatchLabel == findChild);
                if (child is null)
                    // no child matches this value (eg a category unseen during training) - classify at this node
                    break;
                node = child;
            }

            var classification = node.Classification ?? throw new InvalidOperationException("Tree node has no classification - the model may be untrained or corrupt");
            return [(classification, 1f)];
        }
    }
}
