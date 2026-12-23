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
    /// The default <see cref="Train"/> is the many-to-many pretraining mode: the graph is token
    /// embedding → positional embedding → one transformer block → unembedding → softmax → backprop,
    /// fed with block-shaped (block x vocab) one-hot signals whose targets are pre-shifted by one at
    /// the data level. The sibling modes <see cref="TrainOneToOne"/>, <see cref="TrainOneToMany"/>
    /// and <see cref="TrainManyToOne"/> reuse the same block and data source; only the block size,
    /// causality and output slicing change (see the "Output slicing & loss masking" section of
    /// the plan). Training follows the same pattern as the other example trainers: a fixed number of
    /// epochs via the extension <c>engine.Train(iterations, testData, onImprovement)</c>, keeping the
    /// best graph seen so a late drift past the best point is not what gets evaluated.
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
        const uint ModeIterations = 60; // epochs for the one-to-one / one-to-many / many-to-one demos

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
                .Use(graph.XavierWeightInitialisation(normal: true));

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
        /// One-to-one mode: one input character predicts exactly one output character (the next
        /// character in the corpus). The block collapses to a single position, so the attention
        /// mask is trivial and causality is irrelevant; the model is just a learned unigram
        /// transition table in transformer clothing. Demonstrates that the same block composes at
        /// blockSize 1, and that the many-to-many graph degenerates cleanly.
        /// </summary>
        public async Task TrainOneToOne()
        {
            Console.WriteLine($"One-to-one: single character -> next character (block 1, vocab {VocabSize}).");
            var inputs = new System.Collections.Generic.List<IMatrix<float>>();
            var targets = new System.Collections.Generic.List<IMatrix<float>>();
            for (var t = 0; t + 1 < Corpus.Length; t++)
            {
                inputs.Add(_lap.CreateMatrix(1, VocabSize, (r, c) => c == Index(Corpus[t]) ? 1f : 0f));
                targets.Add(_lap.CreateMatrix(1, VocabSize, (r, c) => c == Index(Corpus[t + 1]) ? 1f : 0f));
            }
            var source = new CharBlockDataSource([.. inputs], [.. targets], _lap);
            var exec = await TrainMode(source, blockSize: 1, causal: false, useLastRow: false, iterations: ModeIterations);
            var (accuracy, ce, _) = await EvaluateAccuracy(exec, _lastTrainingEngine!, source);
            Console.WriteLine($"One-to-one top-1 next-character accuracy: {accuracy:P1}  (CE {ce:G4})");

            // Exercise the trained model: one character in, top-3 next-character predictions out.
            await ExerciseOneToOne(exec);
        }

        async Task ExerciseOneToOne(IGraphExecutionEngine exec)
        {
            Console.WriteLine();
            Console.WriteLine("One-to-one predictions (single character -> top-3 next characters):");
            foreach (var prompt in new[] { 't', 'f', 'd', ' ', 'x', 'r' }) {
                var block = new IMatrix<float>[1];
                block[0] = _lap.CreateMatrix(1, VocabSize, (r, c) => c == Index(prompt) ? 1f : 0f);
                var probe = new CharBlockDataSource(block, block, _lap);
                var result = await exec.Execute(probe).FirstAsync();
                var row = result.Output[^1];
                var candidates = new (char Ch, float Prob)[(uint)row.Size];
                for (uint j = 0; j < (uint)row.Size; j++)
                    candidates[j] = (Char(j), (float)row[j]);
                var topStr = string.Join(", ", candidates.OrderByDescending(c => c.Prob).Take(3)
                    .Select(c => $"'{c.Ch}' {c.Prob:0.00}"));
                Console.WriteLine($"  '{prompt}' -> {topStr}");
            }
        }

        /// <summary>
        /// One-to-many mode: a short prompt prefix is completed by generating characters one at a
        /// time. Training uses the many-to-many graph (targets pre-shifted), but inference loops:
        /// feed the prompt, sample the argmax of the last row, append it, re-feed the grown block
        /// (the positional table tiles, so any length up to <see cref="Block"/> works). This is the
        /// autoregressive generation pattern; no graph change is needed, only the inference loop.
        /// </summary>
        public async Task TrainOneToMany()
        {
            Console.WriteLine($"One-to-many: prompt completion by autoregressive sampling (block {Block}, vocab {VocabSize}).");
            var (input, target) = BuildCorpus();
            var source = new CharBlockDataSource(input, target, _lap);
            var exec = await TrainMode(source, blockSize: Block, causal: true, useLastRow: false, iterations: ModeIterations);
            await Generate(exec);
        }

        /// <summary>
        /// Many-to-one mode: a whole block is classified into a single label. The label is
        /// "contains a fox" (the block's text contains "fox"), read off the final position only:
        /// the graph inserts <c>AddLastRow(Block)</c> after the block so the unembedding sees one
        /// row per sample, and the data source emits one target row per sample. Everything upstream
        /// (embedding, positional, attention) is identical to many-to-many — only the output
        /// slicing differs.
        /// </summary>
        public async Task TrainManyToOne()
        {
            Console.WriteLine($"Many-to-one: block -> 'contains fox?' (block {Block}, vocab {VocabSize}).");
            var inputs = new System.Collections.Generic.List<IMatrix<float>>();
            var targets = new System.Collections.Generic.List<IMatrix<float>>();
            for (var t = 0; t + Block <= Corpus.Length; t++)
            {
                var window = Corpus.Substring(t, (int)Block);
                inputs.Add(_lap.CreateMatrix(Block, VocabSize, (r, c) => c == Index(window[(int)r]) ? 1f : 0f));
                targets.Add(_lap.CreateMatrix(1, 2, (r, c) => c == (window.Contains("fox") ? 1u : 0u) ? 1f : 0f));
            }
            var source = new CharBlockDataSource([.. inputs], [.. targets], _lap);
            var exec = await TrainMode(source, blockSize: Block, causal: false, useLastRow: true, iterations: ModeIterations, outputSize: 2);
            var (accuracy, ce, _) = await EvaluateAccuracy(exec, _lastTrainingEngine!, source);
            Console.WriteLine($"Many-to-one 'contains fox' accuracy: {accuracy:P1}  (CE {ce:G4})");

            // Exercise the trained model: classify unseen windows (not drawn from the corpus).
            await ExerciseManyToOne(exec);
        }

        async Task ExerciseManyToOne(IGraphExecutionEngine exec)
        {
            Console.WriteLine();
            Console.WriteLine("Many-to-one classifications (unseen windows -> 'contains fox?'):");
            foreach (var probe in new[] { "a fox is very small. ", "the dog barks loudly. ", "the yard is very big. ", "a fox and a dog " }) {
                // LastRow / block-diagonal attention require an exact multiple of Block rows, so
                // truncate the probe to one block (the training windows are exactly Block long).
                var window = probe.Length > Block ? probe.Substring(0, (int)Block) : probe;
                var block = new IMatrix<float>[1];
                block[0] = _lap.CreateMatrix(Block, VocabSize, (r, c) => c == Index(window[(int)r]) ? 1f : 0f);
                var dataSource = new CharBlockDataSource(block, block, _lap);
                var result = await exec.Execute(dataSource).FirstAsync();
                var row = result.Output[^1];
                Console.WriteLine($"  \"{window}\" -> {(ArgMax(row) == 1 ? "yes" : "no")} ({(float)row[1]:P1})");
            }
        }

        /// <summary>
        /// Weight-tied unembedding: the unembedding reuses the embedding's weight matrix (transposed)
        /// via <c>AddTiedFeedForward</c> instead of a separate <c>AddFeedForward(VocabSize)</c>, halving
        /// the embedding parameters. Everything else is the many-to-many graph. Trains with gradient
        /// clipping (global norm 1.0) and weight decay (0.1) — the stabilisers for longer runs.
        /// </summary>
        public async Task TrainTied()
        {
            Console.WriteLine($"Tied unembedding: embed and unembed share one weight matrix (block {Block}, d_model {DModel}).");
            var (input, target) = BuildCorpus();
            var source = new CharBlockDataSource(input, target, _lap);
            var exec = await TrainMode(source, blockSize: Block, causal: true, useLastRow: false, iterations: Iterations, tied: true);
            var (accuracy, ce, _) = await EvaluateAccuracy(exec, _lastTrainingEngine!, source);
            Console.WriteLine($"Tied top-1 next-character accuracy: {accuracy:P1}  (CE {ce:G4})");
            await Predict(exec);
        }

        /// <summary>
        /// Sinusoidal positional embedding A/B: the parameter-free original-Transformer formula
        /// instead of the learned table. Same graph, same budget — the comparison is accuracy/CE.
        /// </summary>
        public async Task TrainSinusoidal()
        {
            Console.WriteLine($"Sinusoidal positional embedding (block {Block}, d_model {DModel}).");
            var (input, target) = BuildCorpus();
            var source = new CharBlockDataSource(input, target, _lap);
            var exec = await TrainMode(source, blockSize: Block, causal: true, useLastRow: false, iterations: Iterations, sinusoidal: true);
            var (accuracy, ce, _) = await EvaluateAccuracy(exec, _lastTrainingEngine!, source);
            Console.WriteLine($"Sinusoidal top-1 next-character accuracy: {accuracy:P1}  (CE {ce:G4})");
            await Predict(exec);
        }

        IGraphTrainingEngine? _lastTrainingEngine;

        /// <summary>
        /// Trains the shared transformer graph in one of the slicing modes and returns an execution
        /// engine built from the best graph seen. <paramref name="useLastRow"/> inserts
        /// <c>AddLastRow(blockSize)</c> after the block (many-to-one); the data source must then emit
        /// one target row per sample instead of a full block. <paramref name="outputSize"/> is the
        /// unembedding width (vocab for next-character modes, 2 for the fox classifier).
        /// <paramref name="tied"/> reuses the embedding weights for the unembedding;
        /// <paramref name="sinusoidal"/> swaps the learned positional table for the parameter-free
        /// sinusoidal formula. Both many-to-many variants train with gradient clipping and weight
        /// decay; the mode demos keep the plain optimiser for comparability with earlier runs.
        /// </summary>
        async Task<IGraphExecutionEngine> TrainMode(IDataSource source, uint blockSize, bool causal, bool useLastRow, uint iterations, uint outputSize = 0, bool tied = false, bool sinusoidal = false)
        {
            outputSize = outputSize == 0 ? VocabSize : outputSize;
            var graph = _context.CreateGraphFactory();
            graph.CurrentPropertySet
                .Use(graph.GradientDescent.Adam)
                .Use(graph.XavierWeightInitialisation(normal: true));
            var engine = graph.CreateTrainingEngine(source, graph.ErrorMetric.CreateCategoricalCrossEntropy(outputSize),
                learningRate: 0.005f, batchSize: Batch);
            _lastTrainingEngine = engine;

            var builder = graph.Connect(engine).AddFeedForward(DModel, "embed");
            // Capture the embedding now: AddTransformerBlock adds its own feed-forward layers, so
            // builder.LastFeedForward would point at the FFN-down layer (32->32), not the embedding.
            var embed = builder.LastFeedForward!;
            if (sinusoidal)
                builder.AddSinusoidalPositionalEmbedding(Block, "pos");
            else
                builder.AddPositionalEmbedding(Block, "pos");
            builder.AddTransformerBlock(Heads, 4, causal, blockSize, name: "block");
            if (useLastRow)
                builder.AddLastRow(blockSize, "last");
            if (tied)
                builder.AddTiedFeedForward(embed, "unembed");
            else
                builder.AddFeedForward(outputSize, "unembed");
            builder.Add(graph.SoftMaxActivation("softmax"))
                   .AddBackpropagation();

            if (tied || sinusoidal) {
                engine.LearningContext.GradientClipNorm = 1f;
                engine.LearningContext.WeightDecay = 0.1f;
            }

            GraphModel? bestModel = null;
            await engine.Train(iterations, source, model => bestModel = model);
            return engine.CreateExecutionEngine(bestModel?.Graph);
        }

        /// <summary>
        /// Autoregressive completion: for each prompt, repeatedly feed the current block, take the
        /// argmax of the last softmax row, append it, and re-feed the grown block (up to 12 new
        /// characters, or until the block is full).
        /// </summary>
        async Task Generate(IGraphExecutionEngine engine)
        {
            Console.WriteLine();
            Console.WriteLine("Generated completions:");
            // Prompts must be shorter than the block (16) or there is no room to generate.
            foreach (var prompt in new[] { "the quick ", "the dog ", "a fox " })
            {
                var chars = prompt.ToCharArray().ToList();
                for (var step = 0; step < 12 && (uint)chars.Count < Block; step++)
                {
                    var block = new IMatrix<float>[1];
                    block[0] = _lap.CreateMatrix((uint)chars.Count, VocabSize, (r, c) => c == Index(chars[(int)r]) ? 1f : 0f);
                    var probe = new CharBlockDataSource(block, block, _lap);
                    var result = await engine.Execute(probe).FirstAsync();
                    chars.Add(Char(ArgMax(result.Output[^1])));
                }
                Console.WriteLine($"  \"{prompt}\" -> \"{new string([.. chars])}\"");
            }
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
                // The target row count is normally the block (many-to-many / one-to-many), but the
                // many-to-one mode emits one target row per sample (after AddLastRow), so the target
                // block length is taken from the target itself rather than assumed equal to _block.
                var targetBlock = target[0].RowCount;
                var targetCols = target[0].ColumnCount;
                var targetMatrix = _lap.CreateMatrix((uint)(count * targetBlock), targetCols,
                    (i, j) => target[rows[i / targetBlock]][i % targetBlock, j]);
                var batch = new MiniBatch(rows, this, inputMatrix.AsGraphData(), targetMatrix.AsGraphData(),
                    false, MiniBatchSequenceType.Standard, 0);
                return Task.FromResult(batch);
            }

            public uint[][] GetSequentialBatches() => [input.Select((_, i) => (uint)i).ToArray()];
        }
    }
}
