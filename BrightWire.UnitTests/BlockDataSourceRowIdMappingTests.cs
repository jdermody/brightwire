using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BrightData;
using BrightData.Buffer.Vectorisation;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Engine.Helper;
using BrightWire.ExecutionGraph.Helper;
using BrightWire.Models;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Regression guard for the block-mode data-source row-ID contract (CausalTransformerBlockPlan
    /// Phase 5 follow-up). A block-mode <see cref="IDataSource"/> stacks one (block x vocab) matrix
    /// per requested sample into a single signal. The engine's <c>MiniBatchProvider</c> *shuffles and
    /// chunks* the row ids during training, so <c>Get(rows)</c> must index samples by the requested
    /// row ids (<c>input[rows[i / block]]</c>) and never by position within the batch
    /// (<c>input[i / block]</c>). The original smoke-test/example sources used the position-based
    /// lookup, which silently fed only the first <c>batchSize</c> samples on every mini-batch: the
    /// model memorised a handful of windows, learning speed appeared tied to batch size, and the
    /// evaluation covered the wrong samples. This test drives the real training engine over a corpus
    /// larger than the mini-batch and asserts (a) every emitted block is the sample whose row id was
    /// requested at that position, and (b) a full training epoch covers every sample exactly once.
    /// The bug is in the data-source/engine plumbing and is independent of the graph, so a minimal
    /// feed-forward graph is used to keep the guard fast.
    /// </summary>
    public class BlockDataSourceRowIdMappingTests : UnitTestBase
    {
        /// <summary>
        /// One recorded <see cref="RecordingBlockDataSource.Get"/> call: the requested row ids plus the
        /// per-row argmax tokens of the emitted input/target matrices.
        /// </summary>
        internal sealed record BlockCall(uint[] Rows, uint[] InputTokens, uint[] TargetTokens);

        const uint Block = 4;       // rows per sample
        const uint Vocab = 8;       // one-hot width
        const uint Samples = 24;    // corpus windows (deliberately > TrainBatch so epochs span multiple shuffled mini-batches)
        const uint TrainBatch = 8;

        /// <summary>
        /// The fixed indexing convention, shared by the smoke test and the ExampleCode transformer
        /// trainer: sample lookup by requested row id, not by batch position.
        /// </summary>
        static uint SampleIdForSignalRow(uint[] rows, uint block, uint signalRow) => rows[signalRow / block];

        /// <summary>
        /// A block-mode source with the *correct* row-id indexing. Records, per <see cref="Get"/> call,
        /// the requested row ids and the per-row argmax tokens of the emitted input/target matrices so
        /// the test can verify which samples were actually fed.
        /// </summary>
        sealed class RecordingBlockDataSource(
            IMatrix<float>[] input,
            IMatrix<float>[] target,
            LinearAlgebraProvider<float> lap,
            List<BlockCall> calls) : IDataSource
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
                var totalRows = (uint)(count * Block);
                var cols = InputSize;

                var inputMatrix = _lap.CreateMatrix(totalRows, cols, (i, j) => input[SampleIdForSignalRow(rows, Block, i)][i % Block, j]);
                var targetMatrix = _lap.CreateMatrix(totalRows, cols, (i, j) => target[SampleIdForSignalRow(rows, Block, i)][i % Block, j]);

                lock (calls)
                    calls.Add(new BlockCall(
                        rows.ToArray(),
                        [.. inputMatrix.AllRowsAsReadOnly(true).Select(ArgMax)],
                        [.. targetMatrix.AllRowsAsReadOnly(true).Select(ArgMax)]));

                var batch = new MiniBatch(rows, this, inputMatrix.AsGraphData(), targetMatrix.AsGraphData(),
                    false, MiniBatchSequenceType.Standard, 0);
                return Task.FromResult(batch);
            }

            public uint[][] GetSequentialBatches() => [input.Select((_, i) => (uint)i).ToArray()];

            static uint ArgMax(IReadOnlyVector<float> v)
            {
                uint best = 0;
                for (uint j = 1; j < (uint)v.Size; j++)
                    if (v[j] > v[best])
                        best = j;
                return best;
            }
        }

        static IMatrix<float> OneHot(LinearAlgebraProvider<float> lap, Func<uint, uint> classForRow)
            => lap.CreateMatrix(Block, Vocab, (r, c) => c == classForRow(r) ? 1f : 0f);

        [Fact]
        public async Task TrainingEpochFeedsEveryRequestedSampleInOrder()
        {
            var lap = _context.LinearAlgebraProvider;

            // Each sample s gets the token sequence (s*7 + r) mod Vocab - deterministic, and input and
            // target stay row-for-row paired per sample.
            var input = Enumerable.Range(0, (int)Samples)
                .Select(s => OneHot(lap, r => (uint)((s * 7 + r) % Vocab))).ToArray();
            var target = Enumerable.Range(0, (int)Samples)
                .Select(s => OneHot(lap, r => (uint)((s * 7 + r + 1) % Vocab))).ToArray();

            var calls = new List<BlockCall>();
            var source = new RecordingBlockDataSource(input, target, lap, calls);

            var graph = _context.CreateGraphFactory();
            graph.CurrentPropertySet
                .Use(graph.GradientDescent.Adam)
                .Use(graph.WeightInitialisation.Xavier);
            var engine = graph.CreateTrainingEngine(source, graph.ErrorMetric.CreateCategoricalCrossEntropy(Vocab),
                learningRate: 0.01f, batchSize: TrainBatch);

            graph.Connect(engine)
                .AddFeedForward(16, "embed")
                .AddFeedForward(Vocab, "unembed")
                .Add(graph.SoftMaxActivation("softmax"))
                .AddBackpropagation();

            // one training epoch over the engine's own (shuffled) mini-batches
            calls.Clear();
            await engine.Train(new GraphExecutionContext(engine));

            calls.Should().NotBeEmpty();
            var batchesPerEpoch = (Samples + TrainBatch - 1) / TrainBatch;
            calls.Should().HaveCount((int)batchesPerEpoch, "one epoch should feed exactly ceil(RowCount/batchSize) mini-batches");

            // sanity: the engine really does hand out shuffled (non-contiguous) row ids, so the test
            // is not vacuously passing on a lucky in-order batch (the context is seeded => deterministic).
            calls.Should().Contain(c => !c.Rows.SequenceEqual(c.Rows.OrderBy(x => x)),
                "the training engine is expected to shuffle mini-batch row ids (the condition this guard exists for)");

            // (a) per batch: the block at position k must be exactly the sample whose row id sits at
            //     position k of the requested rows, for BOTH input and target.
            var inputTokens = input.Select(m => m.AllRowsAsReadOnly(true).Select(ArgMaxOfRow).ToArray()).ToArray();
            var targetTokens = target.Select(m => m.AllRowsAsReadOnly(true).Select(ArgMaxOfRow).ToArray()).ToArray();
            foreach (var call in calls) {
                call.Rows.Should().NotBeEmpty();
                call.Rows.Length.Should().BeLessThanOrEqualTo((int)TrainBatch);
                call.InputTokens.Should().HaveCount((int)call.Rows.Length * (int)Block);
                for (var k = 0; k < call.Rows.Length; k++) {
                    var expectedInput = inputTokens[call.Rows[k]];
                    var expectedTarget = targetTokens[call.Rows[k]];
                    call.InputTokens.Skip((int)(k * Block)).Take((int)Block)
                        .Should().Equal(expectedInput, $"mini-batch position {k} (row id {call.Rows[k]}) must feed that sample's input block");
                    call.TargetTokens.Skip((int)(k * Block)).Take((int)Block)
                        .Should().Equal(expectedTarget, $"mini-batch position {k} (row id {call.Rows[k]}) must feed that sample's paired target block");
                }
            }

            // (b) whole epoch: every sample is fed exactly once across the epoch's mini-batches.
            //     With the historical position-based indexing this collapses to only [0..TrainBatch).
            var fedSamples = calls.SelectMany(c => c.Rows).ToArray();
            fedSamples.Should().HaveCount((int)Samples);
            fedSamples.Should().OnlyHaveUniqueItems("each sample must appear exactly once per epoch");
            fedSamples.Should().BeEquivalentTo(Enumerable.Range(0, (int)Samples).Select(i => (uint)i),
                "a full training epoch must cover every sample; the batch-position indexing bug feeds only the first batchSize samples");

            static uint ArgMaxOfRow(IReadOnlyVector<float> v)
            {
                uint best = 0;
                for (uint j = 1; j < (uint)v.Size; j++)
                    if (v[j] > v[best])
                        best = j;
                return best;
            }
        }
    }
}
