using BrightData;
using BrightData.Analysis;
using BrightWire.Models.Bayesian;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BrightData.Types;
using BrightData.DataTable.Columns;
using BrightData.DataTable.Rows;

namespace BrightWire.Bayesian.Training
{
    /// <summary>
    /// Simple naive bayes trainer
    /// </summary>
    internal static class NaiveBayesTrainer
    {
        class FrequencyAnalysis
        {
            readonly Dictionary<uint, IDataAnalyser> _column = new();
            readonly Dictionary<uint, Dictionary<string, ulong>> _categoryCounts = new();

            public FrequencyAnalysis(IDataTable table, uint ignoreColumnIndex)
            {
                uint index = 0;
                var metaData = table.ColumnMetaData;
                var columnTypes = table.ColumnTypes;

                for(int i = 0, len = columnTypes.Length; i < len; i++) {
                    if (index != ignoreColumnIndex) {
                        var columnClass = ColumnTypeClassifier.GetClass(columnTypes[i], metaData[i]);
                        if ((columnClass & ColumnClass.Categorical) != 0)
                            _categoryCounts.Add(index, new Dictionary<string, ulong>());
                        else if((columnClass & ColumnClass.Numeric) != 0)
                            _column.Add(index, StaticAnalysers.CreateNumericAnalyser());
                        else
                            throw new NotSupportedException($"Column {index} of type {columnTypes[i]} is neither categorical nor numeric and cannot be used by the naive bayes trainer");
                    }
                    ++index;
                }
            }

            public void Process(GenericTableRow row)
            {
                foreach (var (key, value) in _column) {
                    var obj = row[key];
                    if (obj != null)
                        value.AddObject(obj);
                }
                foreach (var (key, counts) in _categoryCounts) {
                    var category = row[key]?.ToString();
                    if (category != null)
                        counts[category] = counts.TryGetValue(category, out var existing) ? existing + 1 : 1UL;
                }
                ++Total;
            }

            public IEnumerable<KeyValuePair<uint, IDataAnalyser>> Columns => _column;

            public IReadOnlyDictionary<uint, Dictionary<string, ulong>> CategoryCounts => _categoryCounts;

            /// <summary>
            /// Gets the variance of a numeric column, falling back to the population variance when there are not enough samples
            /// </summary>
            public double? GetColumnVariance(uint columnIndex)
            {
                if (!_column.TryGetValue(columnIndex, out var analyser))
                    return null;
                var metaData = new MetaData();
                analyser.WriteTo(metaData);
                var analysis = metaData.GetNumericAnalysis();
                return analysis.SampleVariance ?? analysis.PopulationVariance;
            }

            public ulong Total { get; private set; } = 0;
        }

        public static async Task<NaiveBayes> Train(IDataTable table)
        {
            // analyse the table to get the set of class values
            var targetColumn = table.GetTargetColumnOrThrow();

            // analyse each row by its classification
            var rowsByClassification = new Dictionary<string, FrequencyAnalysis>();
            // a global analysis provides a pooled variance fallback for classes that have too few samples of their own
            FrequencyAnalysis? globalAnalysis = null;
            ulong rowCount = 0;
            await foreach(var row in table.EnumerateRows()) {
                var targetValue = row[targetColumn];
                if (targetValue == null)
                    continue;
                var target = targetValue.ToString();
                if (target == null)
                    continue;
                globalAnalysis ??= new FrequencyAnalysis(table, targetColumn);
                if (!rowsByClassification.TryGetValue(target, out var analysis))
                    rowsByClassification.Add(target, analysis = new FrequencyAnalysis(table, targetColumn));
                analysis.Process(row);
                globalAnalysis.Process(row);
                ++rowCount;
            }

            if (globalAnalysis == null)
                return new NaiveBayes();

            // build the global vocabulary of categories for each categorical column,
            // so that every category seen in any class is represented in every class summary
            var categoryVocabulary = new Dictionary<uint, HashSet<string>>();
            foreach (var frequency in rowsByClassification.Values) {
                foreach (var (columnIndex, counts) in frequency.CategoryCounts) {
                    if (!categoryVocabulary.TryGetValue(columnIndex, out var vocabulary))
                        categoryVocabulary.Add(columnIndex, vocabulary = []);
                    foreach (var category in counts.Keys)
                        vocabulary.Add(category);
                }
            }

            // create the per-class summaries from the frequency table
            var classList = new List<NaiveBayes.ClassSummary>();
            foreach (var (classLabel, frequency) in rowsByClassification) {
                var columnList = new List<NaiveBayes.Column>();

                // numeric columns are modelled with a Gaussian distribution
                foreach (var (key, dataAnalyser) in frequency.Columns) {
                    var metaData = new MetaData();
                    dataAnalyser.WriteTo(metaData);
                    if (metaData.IsNumeric()) {
                        var analysis = metaData.GetNumericAnalysis();
                        // fall back to the pooled variance when the class has too few samples of its own,
                        // so that all classes share the same set of columns and remain comparable
                        var variance = analysis.SampleVariance ?? globalAnalysis.GetColumnVariance(key);
                        if (variance != null) {
                            var mean = analysis.Mean;
                            columnList.Add(new NaiveBayes.Column {
                                Type = NaiveBayes.ColumnType.ContinuousGaussian,
                                ColumnIndex = key,
                                Mean = mean,
                                Variance = variance.Value
                            });
                        }
                    }
                }

                // categorical columns use Laplace smoothed probabilities over the global vocabulary
                foreach (var (columnIndex, counts) in frequency.CategoryCounts) {
                    if (!categoryVocabulary.TryGetValue(columnIndex, out var vocabulary) || vocabulary.Count == 0)
                        continue;
                    var total = 0.0;
                    foreach (var count in counts.Values)
                        total += count;
                    var denominator = total + vocabulary.Count;
                    var list = new List<NaiveBayes.CategoricalProbability>(vocabulary.Count);
                    foreach (var category in vocabulary) {
                        counts.TryGetValue(category, out var count);
                        var categoryProbability = (count + 1) / denominator;
                        list.Add(new NaiveBayes.CategoricalProbability {
                            Category = category,
                            LogProbability = Math.Log(categoryProbability),
                            Probability = categoryProbability
                        });
                    }

                    columnList.Add(new NaiveBayes.Column {
                        Type = NaiveBayes.ColumnType.Categorical,
                        ColumnIndex = columnIndex,
                        Probability = list.ToArray()
                    });
                }

                var probability = (double)frequency.Total / rowCount;
                classList.Add(new NaiveBayes.ClassSummary {
                    Label = classLabel,
                    ColumnSummary = columnList.ToArray(),
                    LogPrior = Math.Log(probability),
                    Prior = probability
                });
            }

            return new NaiveBayes {
                Class = classList.ToArray()
            };
        }
    }
}
