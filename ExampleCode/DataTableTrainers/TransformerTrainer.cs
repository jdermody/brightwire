using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BrightData;
using BrightData.Buffer.Vectorisation;
using BrightData.LinearAlgebra;
using BrightWire;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Engine.Helper;
using BrightWire.ExecutionGraph.Helper;
using BrightWire.Models;

namespace ExampleCode.DataTableTrainers
{
    /// <summary>
    /// A nanoGPT-style char-level next-token prediction trainer built on the composed transformer block
    /// (Phase 5 of plans/CausalTransformerBlockPlan.md). Unlike the CI smoke test
    /// (<c>TransformerSmokeTests</c>, kept small and fast), this is the interactive/demonstration twin:
    /// it trains a slightly larger model over a real (if short) text corpus, reports the loss and
    /// perplexity as it learns, and then shows the model predicting the next character from a prompt.
    ///
    /// The graph is: token embedding → positional embedding → one transformer block → unembedding →
    /// softmax → backprop, fed with block-shaped (block x vocab) one-hot signals in the many-to-many
    /// pretraining mode (targets pre-shifted by one at the data level).
    /// </summary>
    internal class TransformerTrainer
    {
        // A repetitive corpus with enough length (~2000 chars, thousands of windows) that the model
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
        const uint Heads = 2;     // attention heads (less capacity = less memorization)
        const uint Batch = 16;    // samples stacked per mini-batch

        readonly BrightDataContext _context;
        readonly char[] _vocab;
        readonly LinearAlgebraProvider<float> _lap;
        IGraphTrainingEngine? _engine;
        IDataSource? _source;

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

            var (input, target) = BuildCorpus();

            var graph = _context.CreateGraphFactory();
            graph.CurrentPropertySet
                .Use(graph.GradientDescent.Adam)
                .Use(graph.WeightInitialisation.Xavier);

            var source = new CharBlockDataSource(input, target, _lap);
            _source = source;

            _engine = graph.CreateTrainingEngine(source, graph.ErrorMetric.CreateCategoricalCrossEntropy(VocabSize), learningRate: 0.005f, batchSize: Batch);

            graph.Connect(_engine)
                .AddFeedForward(DModel, "embed")
                .AddPositionalEmbedding(Block, "pos")
                .AddTransformerBlock(Heads, 4, causal: true, blockSize: Block, name: "block")
                .AddFeedForward(VocabSize, "unembed")
                .Add(graph.SoftMaxActivation("softmax"))
                .AddBackpropagation();

            // Train with early stopping: on this small corpus the model reaches its best point quickly
            // and then drifts past it (training loss climbs even at a tiny learning rate), so a fixed
            // iteration count would ride the curve back up. We stop once the loss stops improving for a
            // few epochs - the standard remedy - and the printed curve therefore drops and levels off
            // rather than dropping and climbing. The per-epoch evaluation is consistent because the
            // block-diagonal causal mask makes the loss independent of mini-batch packing.
            var execContext = new GraphExecutionContext(_engine);
            const int maxEpochs = 60, patience = 5;
            var best = float.PositiveInfinity;
            var withoutImprovement = 0;
            for (var epoch = 1; epoch <= maxEpochs; epoch++) {
                await _engine.Train(execContext);
                float loss = 0;
                await _engine.Test(source, batchSize: Batch, values: (e, _, _) => loss = e);
                Console.WriteLine($"Epoch {epoch,2}: loss {loss:G5}");
                if (loss < best) {
                    best = loss;
                    withoutImprovement = 0;
                } else if (++withoutImprovement >= patience) {
                    Console.WriteLine($"Early stopping at epoch {epoch} (best loss {best:G5})");
                    break;
                }
            }

            var (accuracy, ce, metricErr) = await EvaluateAccuracy(source);
            Console.WriteLine($"Training-set top-1 next-character accuracy: {accuracy:P1}  (self-computed CE {ce:G4}, engine-metric avg {metricErr:G4})");

            await CompareEngines();
            await Predict();
        }

        /// <summary>
        /// Runs one fixed 16-char block through BOTH the training engine's own execution path and the
        /// standalone execution engine, and dumps the final-row distribution from each. This isolates
        /// whether the two paths (same weights, same input) produce different outputs.
        /// </summary>
        async Task CompareEngines()
        {
            // Bisection: build the graph truncated at each stage and measure solo(batch=1) vs
            // stacked(batch=128) batch-invariance at that stage's output. The first stage where a
            // non-zero diff appears is where cross-sample coupling is introduced.
            var chars = Corpus.ToCharArray();
            var N = 128;
            var maxStart = chars.Length - (int)Block;
            var inputs = Enumerable.Range(0, N)
                .Select(k => _lap.CreateMatrix(Block, VocabSize, (r, c) => c == Index(chars[(k * (int)Block) % maxStart + (int)r]) ? 1f : 0f)).ToArray();

            async System.Threading.Tasks.Task<List<float>> Run(IGraphExecutionEngine exec, uint batch)
            {
                var probe = new CharBlockDataSource(inputs, inputs, _lap);
                var flat = new List<float>();
                await foreach (var result in exec.Execute(probe, batch))
                    if (result.Output != null)
                        foreach (var row in result.Output)
                            for (uint j = 0; j < (uint)row.Size; j++) flat.Add(row[j]);
                return flat;
            }

            Console.WriteLine("Bisection - solo(batch=1) vs stacked(batch=128) at each stage:");
            foreach (var stage in new[] { "embed", "pos", "block", "unembed", "softmax" })
            {
                var graph = _context.CreateGraphFactory();
                graph.CurrentPropertySet.Use(graph.GradientDescent.Adam).Use(graph.WeightInitialisation.Xavier);
                var eng2 = graph.CreateTrainingEngine(new CharBlockDataSource(inputs, inputs, _lap),
                    graph.ErrorMetric.CreateCategoricalCrossEntropy(VocabSize), 0.01f, (uint)N);
                var wb = graph.Connect(eng2);
                wb.AddFeedForward(DModel, "embed");
                if (stage != "embed")
                    wb.AddPositionalEmbedding(Block, "pos");
                if (stage == "block" || stage == "unembed" || stage == "softmax")
                    wb.AddTransformerBlock(Heads, 4, causal: true, blockSize: Block, name: "block");
                if (stage == "unembed" || stage == "softmax")
                    wb.AddFeedForward(VocabSize, "unembed");
                if (stage == "softmax")
                    wb.Add(graph.SoftMaxActivation("softmax"));

                var exec = eng2.CreateExecutionEngine(null);
                var solo = await Run(exec, 1);
                var stack = await Run(exec, (uint)N);
                double maxd = 0;
                if (solo.Count == stack.Count)
                    for (int i = 0; i < solo.Count; i++) maxd = Math.Max(maxd, Math.Abs(solo[i] - stack[i]));
                Console.WriteLine($"  stage {stage,-8} solo={solo.Count,6} stack={stack.Count,6} max|diff|={maxd:G4}");
            }
        }

        /// <summary>
        /// Runs the trained model over the whole training source and reports (a) the fraction of positions
        /// whose predicted character (argmax of the output row) matches the target character, and (b) the
        /// mean cross-entropy computed directly from the same output/target vectors. Comparing (b) against
        /// the engine's reported loss shows whether the engine's number reflects these same vectors.
        /// </summary>
        async Task<(float Accuracy, float CrossEntropy, float MetricError)> EvaluateAccuracy(IDataSource source)
        {
            var engine = _engine!.CreateExecutionEngine(null);
            var metric = _engine.LearningContext.ErrorMetric;
            long correct = 0, total = 0;
            double ceSum = 0, metricSum = 0;
            int resultCount = 0;
            await foreach (var result in engine.Execute(source)) {
                if (result.Target is null)
                    continue;
                // the engine's own per-result error, computed on the SAME output/target vectors
                double thisResultMetric = result.CalculateError(metric);
                metricSum += thisResultMetric;
                resultCount++;
                if (resultCount == 1) {
                    // manual per-row CE for this first result, to compare against CalculateError
                    double manual = 0;
                    for (var i = 0; i < result.Output.Length; i++) {
                        double p = result.Output[i][ArgMax(result.Target[i])];
                        if (p <= 0) p = 1e-12;
                        manual += -Math.Log(p);
                    }
                    manual /= result.Output.Length;
                    Console.WriteLine($"  [diag] FIRST result: CalculateError={thisResultMetric:G5}  manual avg -log(p[target])={manual:G5}  rows={result.Output.Length}");
                }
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
        /// Feeds a prompt block through the trained model and prints the predicted next character for
        /// the last position (the argmax of the final softmax row).
        /// </summary>
        async Task Predict()
        {
            if (_engine is null || _source is null)
                return;

            var engine = _engine.CreateExecutionEngine(null);
            Console.WriteLine();
            Console.WriteLine("Next-character predictions (prompt -> predicted next char):");

            // Each prompt is exactly one full block (16 chars) taken verbatim from the corpus, so the
            // model sees an exact training window (no zero-padding, matching positional context) and the
            // predicted character is the corpus's next character.
            foreach (var prompt in new[] { "the quick brown ", "jumps over the l", "the dog barks at", "a fox and a dog " })
            {
                var block = new IMatrix<float>[1];
                block[0] = _lap.CreateMatrix(Block, VocabSize, (r, c) =>
                    r < (uint)prompt.Length ? (c == Index(prompt[(int)r]) ? 1f : 0f) : 0f);
                var probe = new CharBlockDataSource(block, block, _lap);

                var result = await engine.Execute(probe).FirstAsync();
                if (result?.Output is null)
                    continue;

                // the prompt occupies rows 0..prompt.Length-1 and the rest of the block is zero-padded,
                // so the distribution for the character *after the prompt* is at row prompt.Length-1
                // (not the final row, which would be predicting past the padding)
                var row = result.Output[(uint)prompt.Length - 1];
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
        /// convention the attention nodes expect.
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
