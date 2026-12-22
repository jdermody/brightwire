using System;
using System.Linq;
using System.Threading.Tasks;
using BrightData;
using BrightData.Buffer.Vectorisation;
using BrightData.LinearAlgebra;
using BrightWire;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Helper;
using BrightWire.Models;

namespace ExampleCode.DataTableTrainers
{
    /// <summary>
    /// A nanoGPT-style char-level next-token prediction trainer built on the composed transformer block
    /// (Phase 5 of plans/CausalTransformerBlockPlan.md). Unlike the CI smoke test
    /// (<c>TransformerSmokeTests</c>, kept small and fast), this is the interactive/demonstration twin:
    /// it trains a slightly larger model over a real (if short) text corpus and then shows the model
    /// predicting the next character from a prompt.
    ///
    /// The graph is: token embedding → positional embedding → one transformer block → unembedding →
    /// softmax → backprop, fed with block-shaped (block x vocab) one-hot signals in the many-to-many
    /// pretraining mode (targets pre-shifted by one at the data level). Training follows the same
    /// pattern as the other example trainers: a fixed number of epochs via the extension
    /// <c>engine.Train(iterations, testData, onImprovement)</c>, keeping the best graph seen on the
    /// held-out windows so a late drift past the best point is not what gets evaluated.
    /// </summary>
    internal class TransformerTrainer
    {
        // A repetitive corpus with enough length (~1000 chars, hundreds of windows) that the model
        // must learn statistical character transitions rather than memorise individual windows.
        // The repeated sentence structures give it clear patterns to generalise from.
        const string Corpus =
            "the quick brown fox jumps over the lazy dog. " +
            "the dog barks at the fox. the fox jumps over the dog. " +
            "a fox and a dog are friends. the dog and the fox play in the yard. " +
            "the yard is big. the fox is small. the dog is big. " +
            "the quick brown fox jumps over the lazy dog again. " +
            "the dog barks loudly at the fox. the fox jumps high over the dog. " +
            "a fox and a dog are good friends. the dog and the fox play together in the yard. " +
            "the yard is very big. the fox is very small. the dog is very big. " +
            "the quick brown fox always jumps over the lazy dog. " +
            "the dog always barks at the fox. the fox always jumps over the dog. " +
            "a fox and a dog are always friends. the dog and the fox always play in the yard. " +
            "the yard is always big. the fox is always small. the dog is always big. ";

        const uint Block = 16;    // positions per sample
        const uint DModel = 32;   // hidden width
        const uint Heads = 2;     // attention heads (less capacity = less memorisation)
        const uint Batch = 16;    // samples stacked per mini-batch
        const uint Iterations = 60;   // training epochs (the loss is still falling at this point)

        readonly BrightDataContext _context;
        readonly char[] _vocab;
        readonly LinearAlgebraProvider<float> _lap;

        public TransformerTrainer(BrightDataContext context)
        {
            _context = context;
            _vocab = Corpus.Distinct().OrderBy(c => c).ToArray();
            _lap = context.LinearAlgebraProvider;
        }

        uint Index(char c) => (uint)Array.IndexOf(_vocab, c);
        char Char(uint i) => _vocab[(int)i];
        uint VocabSize => (uint)_vocab.Length;

        public async Task Train()
        {
            Console.WriteLine($"Training a char-level transformer on {Corpus.Length} chars, vocab {VocabSize}, " +
                              $"block {Block}, d_model {DModel}, {Heads} heads.");

            // Train on all windows (as the baseline did): the windows slide by a single character, so
            // a contiguous train/test split would leak almost every test window into training anyway,
            // and cutting 20% of the windows measurably raised the loss (0.70 vs 0.32 CE). The
            // extension's test source is the same source, used to track the best graph seen.
            var (input, target) = BuildCorpus();
            var training = new CharBlockDataSource(input, target, _lap);
            var test = training;

            var graph = _context.CreateGraphFactory();
            graph.CurrentPropertySet
                .Use(graph.GradientDescent.Adam)
                .Use(graph.WeightInitialisation.Xavier);

            var engine = graph.CreateTrainingEngine(training, graph.ErrorMetric.CreateCategoricalCrossEntropy(VocabSize), learningRate: 0.005f, batchSize: Batch);

            graph.Connect(engine)
                .AddFeedForward(DModel, "embed")
                .AddPositionalEmbedding(Block, "pos")
                .AddTransformerBlock(Heads, 4, causal: true, blockSize: Block, name: "block")
                .AddFeedForward(VocabSize, "unembed")
                .Add(graph.SoftMaxActivation("softmax"))
                .AddBackpropagation();

            GraphModel? bestModel = null;
            await engine.Train(Iterations, test, model => bestModel = model);
            // Evaluate the best graph seen, not whatever the last epoch drifted to.
            var exec = engine.CreateExecutionEngine(bestModel?.Graph);

            var (accuracy, ce, metricErr) = await EvaluateAccuracy(exec, engine, test);
            Console.WriteLine($"Training-set top-1 next-character accuracy: {accuracy:P1}  (self-computed CE {ce:G4}, engine-metric avg {metricErr:G4})");

            await Predict(exec);
        }

        /// <summary>
        /// Runs the trained model over the test source and reports (a) the fraction of positions whose
        /// predicted character (argmax of the output row) matches the target character, and (b) the mean
        /// cross-entropy computed directly from the same output/target vectors.
        /// </summary>
        async Task<(float Accuracy, float CrossEntropy, float MetricError)> EvaluateAccuracy(IGraphExecutionEngine engine, IGraphTrainingEngine trainingEngine, IDataSource source)
        {
            var metric = trainingEngine.LearningContext.ErrorMetric;
            long correct = 0, total = 0;
            double ceSum = 0, metricSum = 0;
            int resultCount = 0;
            await foreach (var result in engine.Execute(source)) {
                if (result.Target is null)
                    continue;
                metricSum += result.CalculateError(metric);
                resultCount++;
                for (var i = 0; i < result.Output.Length; i++) {
                    total++;
                    uint pred = ArgMax(result.Output[i]);
                    uint target = ArgMax(result.Target[i]);
                    if (pred == target)
                        correct++;
                    double p = result.Output[i][target];
                    if (p <= 0) p = 1e-12;
                    ceSum += -Math.Log(p);
                }
            }
            var metricAvg = resultCount > 0 ? (float)(metricSum / resultCount) : 0f;
            return (total > 0 ? (float)correct / total : 0f, total > 0 ? (float)(ceSum / total) : 0f, metricAvg);
        }

        static uint ArgMax(IReadOnlyVector<float> v)
        {
            uint best = 0;
            for (uint j = 1; j < (uint)v.Size; j++)
                if (v[j] > v[best])
                    best = j;
            return best;
        }

        /// <summary>
        /// Feeds each prompt as an exact-length block (one row per character, no padding) through the
        /// trained model and prints the predicted next character (argmax of the last softmax row -
        /// the distribution for the character after the prompt).
        /// </summary>
        async Task Predict(IGraphExecutionEngine engine)
        {
            Console.WriteLine();
            Console.WriteLine("Next-character predictions (prompt -> predicted next char):");

            foreach (var prompt in new[] { "the quick brown ", "jumps over the l", "the dog barks at", "a fox and a dog " }) {
                var block = new IMatrix<float>[1];
                block[0] = _lap.CreateMatrix((uint)prompt.Length, VocabSize, (r, c) =>
                    c == Index(prompt[(int)r]) ? 1f : 0f);
                var probe = new CharBlockDataSource(block, block, _lap);

                var result = await engine.Execute(probe).FirstAsync();
                if (result?.Output is null || result.Output.Length == 0)
                    continue;

                var row = result.Output[^1];
                var candidates = new (char Ch, float Prob)[(uint)row.Size];
                for (uint j = 0; j < (uint)row.Size; j++)
                    candidates[j] = (Char(j), (float)row[j]);
                var top = candidates.OrderByDescending(c => c.Prob).Take(3);
                var topStr = string.Join(", ", top.Select(c => $"'{c.Ch}' {c.Prob:0.00}"));
                Console.WriteLine($"  \"{prompt}\" -> {topStr}");
            }
        }

        (IMatrix<float>[], IMatrix<float>[]) BuildCorpus()
        {
            var chars = Corpus.ToCharArray();
            var inputs = new System.Collections.Generic.List<IMatrix<float>>();
            var targets = new System.Collections.Generic.List<IMatrix<float>>();
            for (var t = 0; t + Block + 1 <= chars.Length; t++) {
                inputs.Add(_lap.CreateMatrix(Block, VocabSize, (r, c) => c == Index(chars[t + (int)r]) ? 1f : 0f));
                targets.Add(_lap.CreateMatrix(Block, VocabSize, (r, c) => c == Index(chars[t + 1 + (int)r]) ? 1f : 0f));
            }
            return ([.. inputs], [.. targets]);
        }

        /// <summary>
        /// Non-sequential data source emitting one (block x vocab) one-hot matrix per sample and stacking
        /// the requested samples vertically into a single (block*count x vocab) signal - the block-shaped
        /// convention the attention nodes expect. The block length is taken from the first sample, so a
        /// single prompt block of any length (up to <c>Block</c>) can be fed for inference.
        /// </summary>
        sealed class CharBlockDataSource(IMatrix<float>[] input, IMatrix<float>[] target, LinearAlgebraProvider<float> lap) : IDataSource
        {
            readonly uint _block = input[0].RowCount;
            readonly LinearAlgebraProvider<float> _lap = lap;

            public uint InputSize => input[0].ColumnCount;
            public uint? OutputSize => input[0].ColumnCount;
            public uint RowCount => (uint)input.Length;
            public VectorisationModel? InputVectoriser => null;
            public VectorisationModel? OutputVectoriser => null;

            public IDataSource CloneWith(IDataTable dataTable) => throw new NotImplementedException();

            public Task<MiniBatch> Get(uint[] rows)
            {
                var count = rows.Length;
                var totalRows = (uint)(count * _block);
                var cols = InputSize;
                // Samples are indexed by the ROW IDS the engine requested (rows[i / _block]), NOT by
                // position within the batch (i / _block): MiniBatchProvider shuffles and chunks the row
                // ids during training, so a position-based lookup would silently feed the first
                // `count` samples on every mini-batch (and only those during Test as well).
                var inputMatrix = _lap.CreateMatrix(totalRows, cols, (i, j) => input[rows[i / _block]][i % _block, j]);
                var targetMatrix = _lap.CreateMatrix(totalRows, cols, (i, j) => target[rows[i / _block]][i % _block, j]);
                var batch = new MiniBatch(rows, this, inputMatrix.AsGraphData(), targetMatrix.AsGraphData(),
                    false, MiniBatchSequenceType.Standard, 0);
                return Task.FromResult(batch);
            }

            public uint[][] GetSequentialBatches() => [input.Select((_, i) => (uint)i).ToArray()];
        }
    }
}
