using System;
using BrightWire.Bayesian.Training;
using BrightWire.Helper;
using BrightWire.Models.Bayesian;
using BrightWire.Models.InstanceBased;
using BrightWire.TreeBased.Training;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BrightData;
using BrightData.LinearAlgebra;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Node;
using BrightWire.InstanceBased.Training;
using BrightWire.Models;
using BrightWire.Models.TreeBased;
using BrightData.Types;

namespace BrightWire
{
    public static partial class ExtensionMethods
    {
        /// <summary>
        /// Random projections allow you to reduce the dimensions of a matrix while still preserving significant information
        /// </summary>
        /// <param name="lap">Linear algebra provider</param>
        /// <param name="fixedSize">The vector size to reduce from</param>
        /// <param name="reducedSize">The vector size to reduce to</param>
        /// <param name="sparsity">The sparsity of the projection matrix: entries are sampled from {-1, 0, +1} with probabilities
        /// [1/(2s), 1 - 1/s, 1/(2s)], so larger values produce sparser matrices (must be at least 1)</param>
        /// <returns></returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown if the sparsity is less than 1</exception>
        public static IRandomProjection CreateRandomProjection(this LinearAlgebraProvider<float> lap, uint fixedSize, uint reducedSize, int sparsity = 3)
        {
            if (sparsity < 1)
                throw new ArgumentOutOfRangeException(nameof(sparsity), sparsity, "Sparsity must be at least 1");
            return new RandomProjection(lap, fixedSize, reducedSize, sparsity);
        }

        /// <summary>
        /// Find the next set of state transitions from a pair of observations
        /// </summary>
        /// <typeparam name="T">The type of the model</typeparam>
        /// <param name="model">A markov model saved to a dictionary</param>
        /// <param name="item1">The first observation</param>
        /// <param name="item2">The second observation</param>
        /// <returns>The list of state transitions or null if nothing was found</returns>
        public static MarkovModelStateTransition<T>[]? GetTransitions<T>(this Dictionary<MarkovModelObservation2<T>, MarkovModelStateTransition<T>[]?> model, T item1, T item2) where T: notnull
        {
            var observation = new MarkovModelObservation2<T>(item1, item2);
            return model.GetValueOrDefault(observation);
        }

        /// <summary>
        /// Find the next set of state transitions from a tuple of observations
        /// </summary>
        /// <typeparam name="T">The type of the model</typeparam>
        /// <param name="model">A markov model saved to a dictionary</param>
        /// <param name="item1">The first observation</param>
        /// <param name="item2">The second observation</param>
        /// <param name="item3">The third observation</param>
        /// <returns>The list of state transitions or null if nothing was found</returns>
        public static MarkovModelStateTransition<T>[]? GetTransitions<T>(this Dictionary<MarkovModelObservation3<T>, MarkovModelStateTransition<T>[]?> model, T item1, T item2, T item3) where T : notnull
        {
            var observation = new MarkovModelObservation3<T>(item1, item2, item3);
            return model.GetValueOrDefault(observation);
        }

        /// <summary>
        /// Non-negative matrix factorisation - clustering based on matrix factorisation. Only applicable for training data that is non-negative.
        /// </summary>
        /// <param name="data">The training data</param>
        /// <param name="lap">Linear algebra provider</param>
        /// <param name="k">The number of clusters</param>
        /// <param name="maxIterations">The maximum number of iterations</param>
        /// <returns>A list of k clusters</returns>
        public static uint[][] Nnmf(this IReadOnlyVector<float>[] data, LinearAlgebraProvider<float> lap, uint k, uint maxIterations = 1000)
        {
            var clusterer = lap.Context.NewNNMFClustering(maxIterations);
            return clusterer.Cluster(data, k, DistanceMetric.Euclidean);
        }

        /// <summary>
        /// K Nearest Neighbours is an instance based classification method that uses examples from training data to predict classifications
        /// </summary>
        /// <param name="data">The training data</param>
        public static Task<KNearestNeighbours> TrainKNearestNeighbours(this IDataTable data)
        {
            return KnnClassificationTrainer.Train(data);
        }


        /// <summary>
        /// Random forests are built on a bagged collection of features to try to capture the most salient points of the training data without overfitting
        /// </summary>
        /// <param name="data">The training data</param>
        /// <param name="b">The number of trees in the forest</param>
        /// <param name="baggedRowCount"></param>
        /// <param name="config"></param>
        /// <returns>A model that can be used for classification</returns>
        public static Task<RandomForest> TrainRandomForest(this IDataTable data, uint b = 100, uint? baggedRowCount = null, DecisionTreeTrainer.Config? config = null)
        {
            return RandomForestTrainer.Train(data, b, baggedRowCount, config);
        }

        /// <summary>
        /// Decision trees build a logical tree to classify data. Various measures can be specified to prevent overfitting.
        /// </summary>
        /// <param name="data">The training data</param>
        /// <param name="config"></param>
        /// <returns>A model that can be used for classification</returns>
        public static DecisionTree TrainDecisionTree(this IDataTable data, DecisionTreeTrainer.Config? config = null)
        {
            return DecisionTreeTrainer.Train(data, config);
        }

        /// <summary>
        /// Multinomial naive bayes preserves the count of each feature within the model. Useful for long documents.
        /// </summary>
        /// <param name="data">The training data</param>
        /// <returns>A model that can be used for classification</returns>
        public static MultinomialNaiveBayes TrainMultinomialNaiveBayes(this IEnumerable<IndexListWithLabel<string>> data)
        {
            var trainer = new MultinomialNaiveBayesTrainer();
            foreach (var (classification, indexList) in data)
                trainer.AddClassification(classification, indexList);
            return trainer.Train();
        }

        /// <summary>
        /// Finds the target column and the single index list column of features for naive bayes training
        /// </summary>
        static (uint TargetColumnIndex, uint IndexListColumnIndex) GetNaiveBayesColumnsOrThrow(this IDataTable table)
        {
            var targetColumnIndex = table.GetTargetColumnOrThrow();
            var indexListColumns = table.ColumnTypes
                .Select((c, i) => (ColumnType: c, Index: (uint)i))
                .Where(c => c.ColumnType == BrightDataType.IndexList)
                .Select(c => c.Index)
                .ToArray();

            if (indexListColumns.Length == 0)
                throw new ArgumentException("No index list column was found on the table - naive bayes training requires one column of type IndexList", nameof(table));
            if (indexListColumns.Length > 1)
                throw new ArgumentException($"Multiple index list columns were found on the table (indices {string.Join(", ", indexListColumns)}) - naive bayes training requires exactly one", nameof(table));

            var indexListColumnIndex = indexListColumns[0];
            if (indexListColumnIndex == targetColumnIndex)
                throw new ArgumentException("The target column is also the index list column - no index list column of features remains", nameof(table));

            return (targetColumnIndex, indexListColumnIndex);
        }

        /// <summary>
        /// Multinomial naive bayes preserves the count of each feature within the model. Useful for long documents.
        /// </summary>
        /// <param name="table">The training data table that must have an index-list based column to classify against</param>
        /// <returns></returns>
        public static async Task<MultinomialNaiveBayes> TrainMultinomialNaiveBayes(this IDataTable table)
        {
            var (targetColumnIndex, indexListColumnIndex) = table.GetNaiveBayesColumnsOrThrow();
            var data = await table.MapRows(row => new IndexListWithLabel<string>(row.Get<string>(targetColumnIndex), row.Get<IndexList>(indexListColumnIndex)));
            return data.TrainMultinomialNaiveBayes();
        }

        /// <summary>
        /// Bernoulli naive bayes treats each feature as either 1 or 0 - all feature counts are discarded. Useful for short documents.
        /// </summary>
        /// <param name="data">The training data</param>
        /// <returns>A model that can be used for classification</returns>
        public static BernoulliNaiveBayes TrainBernoulliNaiveBayes(this IEnumerable<IndexListWithLabel<string>> data)
        {
            var trainer = new BernoulliNaiveBayesTrainer();
            foreach (var (classification, indexList) in data)
                trainer.AddClassification(classification, indexList);
            return trainer.Train();
        }

        /// <summary>
        /// Bernoulli naive bayes treats each feature as either 1 or 0 - all feature counts are discarded. Useful for short documents.
        /// </summary>
        /// <param name="table">The training data table that must have an index-list based column</param>
        /// <returns>A model that can be used for classification</returns>
        public static async Task<BernoulliNaiveBayes> TrainBernoulliNaiveBayes(this IDataTable table)
        {
            var (targetColumnIndex, indexListColumnIndex) = table.GetNaiveBayesColumnsOrThrow();
            var data = await table.MapRows(row => new IndexListWithLabel<string>(row.Get<string>(targetColumnIndex), row.Get<IndexList>(indexListColumnIndex)));
            return data.TrainBernoulliNaiveBayes();
        }

        /// <summary>
        /// Naive bayes is a classifier that assumes conditional independence between all features
        /// </summary>
        /// <param name="table">The training data provider</param>
        /// <returns>A naive bayes model</returns>
        public static Task<NaiveBayes> TrainNaiveBayes(this IDataTable table)
        {
            return NaiveBayesTrainer.Train(table);
        }

        /// <summary>
        /// Finds the classification with the highest weight (the first classification wins ties)
        /// </summary>
        /// <param name="classifications">List of weighted classifications</param>
        /// <returns></returns>
        /// <exception cref="InvalidOperationException">Thrown if no classifications were provided</exception>
        public static string GetBestClassification(this IEnumerable<(string Label, float Weight)> classifications)
        {
            var best = default((string Label, float Weight)?);
            foreach (var classification in classifications) {
                if (best is null || classification.Weight > best.Value.Weight)
                    best = classification;
            }
            return best?.Label ?? throw new InvalidOperationException("No classifications were provided");
        }

        /// <summary>
        /// Trains a neural network with a single hidden layer
        /// </summary>
        /// <param name="graph"></param>
        /// <param name="trainingTable"></param>
        /// <param name="testTable"></param>
        /// <param name="errorMetric"></param>
        /// <param name="learningRate"></param>
        /// <param name="batchSize"></param>
        /// <param name="hiddenLayerSize"></param>
        /// <param name="numIterations"></param>
        /// <param name="activation"></param>
        /// <param name="gradientDescent"></param>
        /// <param name="weightInitialisation"></param>
        /// <returns></returns>
        public static async Task<ExecutionGraphModel?> TrainSimpleNeuralNetwork(this GraphFactory graph,
            IDataTable trainingTable,
            IDataTable testTable,
            IErrorMetric errorMetric,
            float learningRate,
            uint batchSize,
            uint hiddenLayerSize,
            uint numIterations,
            Func<GraphFactory, NodeBase> activation,
            Func<GraphFactory.GradientDescentProvider, ICreateTemplateBasedGradientDescent> gradientDescent,
            Func<GraphFactory.WeightInitialisationProvider, IWeightInitialisation> weightInitialisation
        )
        {
            // set gradient descent and weight initialisation parameters
            graph.CurrentPropertySet
                .Use(gradientDescent(graph.GradientDescent))
                .Use(weightInitialisation(graph.WeightInitialisation))
            ;

            // create the engine
            var trainingData = await graph.CreateDataSource(trainingTable);
            var engine = graph.CreateTrainingEngine(trainingData, errorMetric, learningRate, batchSize);

            // create the network
            graph.Connect(engine)
                // create the initial feed forward layer with activation
                .AddFeedForward(hiddenLayerSize, "hidden")
                .Add(activation(graph))

                // create a second feed forward layer with activation
                .AddFeedForward(engine.DataSource.GetOutputSizeOrThrow(), "output")
                .Add(activation(graph))

                // calculate the error and backpropagate the error signal
                .AddBackpropagation()
            ;

            // train the network, saving the model on each improvement
            ExecutionGraphModel? bestGraph = null;
            var testData = trainingData.CloneWith(testTable);
            await engine.Train(numIterations, testData, model => bestGraph = model.Graph);
            await engine.Test(testData);
            return bestGraph;
        }

        /// <summary>
        /// Calculates the corpus perplexity - the exponential of the mean cross entropy error - from a
        /// sequence of execution results (e.g. from an execution engine). Use with a cross entropy based
        /// metric such as graph.ErrorMetric.CrossEntropy or a categorical cross entropy metric. Note
        /// that averaging per-sample perplexities instead yields the arithmetic mean, not this.
        /// </summary>
        /// <param name="results">The execution results</param>
        /// <param name="crossEntropyMetric">The cross entropy based metric to calculate errors with</param>
        /// <returns></returns>
        public static float Perplexity(this IEnumerable<ExecutionResult> results, IErrorMetric crossEntropyMetric)
            => MathF.Exp(results.Average(r => r.CalculateError(crossEntropyMetric)));
    }
}
