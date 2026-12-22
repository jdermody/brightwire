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
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Phase 0 spike from plans/CausalTransformerBlockPlan.md: confirms that block-shaped
    /// (multi-row) signals - a (block x d) matrix per sample rather than a 1 x N row vector -
    /// flow correctly through the non-sequential training engine's forward pass, the error
    /// metric, and an optimiser update. This is the main architectural risk for the rest of
    /// the plan, so it is validated in isolation before any transformer piece is built.
    /// </summary>
    public class BlockShapeSpikeTests : UnitTestBase
    {
        const uint Block = 4;      // rows per sample (the "block size")
        const uint Vocab = 8;      // input/target width (one-hot class space)
        const uint DModel = 16;    // hidden width
        const uint Samples = 2;    // samples stacked into a single mini-batch

        /// <summary>
        /// A non-sequential data source that emits one (block x vocab) matrix per sample and
        /// stacks the requested samples vertically into a single (block*count x vocab) signal.
        /// This is the shape the attention nodes expect, as opposed to the engine's usual
        /// one-row-per-sample feed.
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

                // Index by the requested row ids, not by batch position (see
                // BlockDataSourceRowIdMappingTests - MiniBatchProvider shuffles and chunks the ids).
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

        static double Sum(IMatrix<float> m)
        {
            var total = 0.0;
            foreach (var row in m.AllRowsAsReadOnly(true))
                total += row.Sum();
            return total;
        }

        [Fact]
        public async Task BlockShapedSignalTrains()
        {
            var lap = _context.LinearAlgebraProvider;

            // deterministic one-hot blocks: sample s, row r -> token (s*Block + r)
            var input = Enumerable.Range(0, (int)Samples)
                .Select(s => OneHot(lap, Block, Vocab, r => (uint)((s * Block + r) % Vocab))).ToArray();
            var target = Enumerable.Range(0, (int)Samples)
                .Select(s => OneHot(lap, Block, Vocab, r => (uint)((s * Block + r + 1) % Vocab))).ToArray();

            var source = new BlockDataSource(input, target, lap);
            source.InputSize.Should().Be(Vocab);

            var graph = _context.CreateGraphFactory();
            var metric = graph.ErrorMetric.CreateCategoricalCrossEntropy(Vocab);
            var engine = graph.CreateTrainingEngine(source, metric, learningRate: 0.05f, batchSize: Samples);

            // token embedding (vocab -> d) -> unembedding (d -> vocab) -> softmax -> backprop.
            // A dimension mismatch anywhere in this chain would throw during the forward pass,
            // so surviving Train/Test with a finite loss proves the (block x d) shape flowed.
            var builder = graph.Connect(engine)
                .AddFeedForward(DModel, "embed");
            var unembed = builder.AddFeedForward(Vocab, "unembed").LastNode!;
            builder.Add(graph.SoftMaxActivation("softmax")).AddBackpropagation();

            var unembedLayer = unembed.Should().BeAssignableTo<IFeedForward>().Subject;
            // weight matrix is (input d x output vocab)
            unembedLayer.Weight.RowCount.Should().Be(DModel);
            unembedLayer.Weight.ColumnCount.Should().Be(Vocab);

            var weightBefore = Sum(unembedLayer.Weight);

            // baseline loss, then one training step, then the loss again
            float? lossBefore = null, lossAfter = null;
            await engine.Test(source, batchSize: Samples, values: (e, _, _) => lossBefore = e);
            await engine.Train(1, source);
            await engine.Test(source, batchSize: Samples, values: (e, _, _) => lossAfter = e);

            var weightAfter = Sum(unembedLayer.Weight);

            lossBefore.Should().NotBeNull();
            lossAfter.Should().NotBeNull();
            (lossBefore!.Value is > float.NegativeInfinity and < float.PositiveInfinity).Should().BeTrue();
            (lossAfter!.Value is > float.NegativeInfinity and < float.PositiveInfinity).Should().BeTrue();
            lossAfter.Value.Should().BeLessThan(lossBefore.Value, "one step should reduce the loss");
            weightAfter.Should().NotBeApproximately(weightBefore, 0, "an optimiser update should change the weights");
        }
    }
}
