using System;
using System.Linq;
using System.Threading.Tasks;
using BrightData;
using BrightData.Buffer.Vectorisation;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Helper;
using BrightWire.Models;
using BrightWire.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Phase 5 smoke trainer (the CI regression guard, kept fast and seeded). Builds the full
    /// decoder-only graph - token embedding → positional embedding → one transformer block →
    /// unembedding → softmax → backprop - and trains a few iterations on a deterministic
    /// next-token task, asserting the loss stays finite throughout and decreases. This is the
    /// end-to-end integration proof that the gradient-checked pieces (Phases 1-4) compose into a
    /// model that actually learns. A richer, interactive twin lives in <c>ExampleCode</c>
    /// (<c>TransformerTrainer</c>).
    /// </summary>
    public class TransformerSmokeTests : UnitTestBase
    {
        const uint Block = 16;    // rows per sample (the block size / positions)
        const uint Vocab = 16;    // one-hot class space
        const uint DModel = 32;   // hidden width
        const uint Heads = 2;     // attention heads
        const uint Samples = 4;   // samples stacked per mini-batch

        /// <summary>
        /// Non-sequential data source emitting one (block x vocab) one-hot matrix per sample and
        /// stacking the requested samples vertically into a single (block*count x vocab) signal -
        /// the block-shaped convention the attention nodes expect (see the Phase 0 spike).
        /// </summary>
        sealed class BlockDataSource(IMatrix<float>[] input, IMatrix<float>[] target, LinearAlgebraProvider<float> lap) : IDataSource
        {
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
                var totalRows = (uint)(count * input[0].RowCount);
                var cols = InputSize;

                // Samples are indexed by the ROW IDS the engine requested (rows[i / Block]), NOT by
                // position within the batch: MiniBatchProvider shuffles and chunks the row ids during
                // training, so a position-based lookup would silently feed only the first `count`
                // samples on every mini-batch (see BlockDataSourceRowIdMappingTests for the
                // regression guard).
                var inputMatrix = _lap.CreateMatrix(totalRows, cols, (i, j) => input[rows[i / Block]][i % Block, j]);
                var targetMatrix = _lap.CreateMatrix(totalRows, cols, (i, j) => target[rows[i / Block]][i % Block, j]);

                var batch = new MiniBatch(rows, this, inputMatrix.AsGraphData(), targetMatrix.AsGraphData(),
                    false, MiniBatchSequenceType.Standard, 0);
                return Task.FromResult(batch);
            }

            public uint[][] GetSequentialBatches() => [input.Select((_, i) => (uint)i).ToArray()];
        }

        static IMatrix<float> OneHot(LinearAlgebraProvider<float> lap, uint rows, uint cols, Func<uint, uint> classForRow)
            => lap.CreateMatrix(rows, cols, (r, c) => c == classForRow(r) ? 1f : 0f);

        [Fact]
        public async Task TransformerLearnsOnNextTokenTask()
        {
            var lap = _context.LinearAlgebraProvider;

            // Deterministic, learnable next-token task: global token at index t is (7t mod Vocab),
            // so the target (next token) is a fixed function of the block. Seeded context => reproducible.
            var totalTokens = Samples * Block;
            var input = Enumerable.Range(0, (int)Samples)
                .Select(s => OneHot(lap, Block, Vocab, r => (uint)((7 * ((s * Block + r) % totalTokens)) % Vocab))).ToArray();
            var target = Enumerable.Range(0, (int)Samples)
                .Select(s => OneHot(lap, Block, Vocab, r => (uint)((7 * ((s * Block + r + 1) % totalTokens)) % Vocab))).ToArray();

            var source = new BlockDataSource(input, target, lap);
            source.InputSize.Should().Be(Vocab);

            var graph = _context.CreateGraphFactory();
            graph.CurrentPropertySet
                .Use(graph.GradientDescent.Adam)
                .Use(graph.WeightInitialisation.Xavier);
            var metric = graph.ErrorMetric.CreateCategoricalCrossEntropy(Vocab);
            var engine = graph.CreateTrainingEngine(source, metric, learningRate: 0.01f, batchSize: Samples);

            // token embedding -> positional embedding -> one transformer block -> unembedding -> softmax -> backprop
            // Every weight-bearing Add* runs under a fresh DeterministicWeightInit (pushed onto the
            // property stack), so the graph is a pure function of the node order instead of a draw from
            // the context's shared seed-0 RNG - the run is reproducible regardless of test order.
            var builder = graph.Connect(engine);
            void WithFreshInit(Action add)
            {
                graph.PushPropertySet(ps => ps.WeightInitialisation = new DeterministicWeightInit(lap));
                try { add(); }
                finally { graph.PopPropertyStack(); }
            }
            WithFreshInit(() => builder.AddFeedForward(DModel, "embed"));
            WithFreshInit(() => builder.AddPositionalEmbedding(Block, "pos"));
            WithFreshInit(() => builder.AddTransformerBlock(Heads, 4, causal: true, blockSize: Block, name: "block"));
            WithFreshInit(() => builder.AddFeedForward(Vocab, "unembed"));
            builder.Add(graph.SoftMaxActivation("softmax"));
            builder.AddBackpropagation();

            // baseline loss, then several training steps, then the loss again
            float? lossBefore = null, lossAfter = null;
            await engine.Test(source, batchSize: Samples, values: (e, _, _) => lossBefore = e);
            await engine.Train(15, source);
            await engine.Test(source, batchSize: Samples, values: (e, _, _) => lossAfter = e);

            lossBefore.Should().NotBeNull();
            lossAfter.Should().NotBeNull();
            (lossBefore!.Value is > float.NegativeInfinity and < float.PositiveInfinity).Should().BeTrue(
                "the initial loss must be finite");
            (lossAfter.Value is > float.NegativeInfinity and < float.PositiveInfinity).Should().BeTrue(
                "the final loss must be finite (no degeneration)");

            // perplexity (exp of the mean cross-entropy) for a human-readable "it learns" signal
            var perplexityBefore = Math.Exp(lossBefore.Value);
            var perplexityAfter = Math.Exp(lossAfter.Value);

            // A meaningful margin (final below ~75% of initial), not merely a strict decrease, so a
            // silent gradient regression that still "ticks down" is caught. DeterministicWeightInit
            // => deterministic, independent of the context RNG.
            lossAfter.Value.Should().BeLessThan(lossBefore.Value * 0.75f,
                $"the transformer must learn: loss should drop below 75% of its initial value " +
                $"(initial {lossBefore:G6}, perplexity {perplexityBefore:G4}; final {lossAfter:G6}, perplexity {perplexityAfter:G4})");
        }
    }
}
