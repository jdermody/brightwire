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
using BrightWire.ExecutionGraph.Helper;
using BrightWire.ExecutionGraph.Node;
using BrightWire.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Real-engine counterpart of <see cref="TransformerBlockTests.StackedSamplesAreIsolatedWhenBlockSizeIsSet"/>:
    /// the <c>TestingContext</c> version proves the mask at the node level, this one proves the same
    /// isolation survives the production <c>TrainingEngine</c>/<c>ExecutionEngine</c> plumbing — real
    /// <c>GraphExecutionContext</c>, <c>MiniBatchProvider</c> chunking, <c>SequenceContextBase</c>
    /// stash handling and the <c>IGraphExecutionEngine.Execute</c> result path. Weights come from
    /// <see cref="DeterministicWeightInit"/> (a fresh instance per node, so the two builds below are
    /// bit-identical) rather than the factory's shared-RNG Gaussian, so "alone" and "stacked" runs
    /// differ only in the batching, never in the parameters.
    /// </summary>
    public class TransformerEngineBlockSizeTests : UnitTestBase
    {
        const uint Block = 4;      // rows per sample
        const uint Vocab = 8;      // one-hot width
        const uint DModel = 8;     // hidden width
        const uint Heads = 2;

        /// <summary>
        /// Non-sequential block-mode source (same shape as <c>TransformerSmokeTests.BlockDataSource</c>):
        /// stacks the requested samples vertically, indexing by the requested row id, never by batch
        /// position. Distinct tokens per sample so a leak is observable in the output distribution.
        /// </summary>
        sealed class BlockDataSource(IMatrix<float>[] input, LinearAlgebraProvider<float> lap) : IDataSource
        {
            public uint InputSize => input[0].ColumnCount;
            public uint? OutputSize => input[0].ColumnCount;
            public uint RowCount => (uint)input.Length;
            public VectorisationModel? InputVectoriser => null;
            public VectorisationModel? OutputVectoriser => null;
            public IDataSource CloneWith(IDataTable dataTable) => throw new NotImplementedException();

            public Task<MiniBatch> Get(uint[] rows)
            {
                var totalRows = (uint)(rows.Length * Block);
                var matrix = lap.CreateMatrix(totalRows, InputSize,
                    (i, j) => input[rows[i / Block]][i % Block, j]);
                var batch = new MiniBatch(rows, this, matrix.AsGraphData(), matrix.AsGraphData(),
                    false, MiniBatchSequenceType.Standard, 0);
                return Task.FromResult(batch);
            }

            public uint[][] GetSequentialBatches() => [input.Select((_, i) => (uint)i).ToArray()];
        }

        static IMatrix<float> OneHot(LinearAlgebraProvider<float> lap, Func<uint, uint> classForRow)
            => lap.CreateMatrix(Block, Vocab, (r, c) => c == classForRow(r) ? 1f : 0f);

        /// <summary>
        /// Runs <paramref name="samples"/> through a real execution engine built from a fresh
        /// deterministic graph, with the given batch size, and returns all output rows in emission
        /// order. Batch size 1 is the "alone" reference; batch size 2 is the stacked run. The graph
        /// is built through <c>WireBuilder</c> (the production path), pushing a fresh
        /// <see cref="DeterministicWeightInit"/> onto the property stack around every weight-bearing
        /// <c>Add*</c> call: <c>GetWeightInitialisation()</c> returns the single instance stored on
        /// the property set, so one shared init would drift its call counter between the "alone"
        /// and "stacked" builds and make them incomparable — a fresh instance per node makes each
        /// build a pure function of the node order.
        /// </summary>
        async Task<IReadOnlyVector<float>[]> RunEngine(IMatrix<float>[] samples, uint blockSize, uint batchSize)
        {
            var lap = _context.LinearAlgebraProvider;
            var factory = new GraphFactory(lap);
            var source = new BlockDataSource(samples, lap);

            void WithFreshInit(Action add)
            {
                factory.PushPropertySet(ps => ps.WeightInitialisation = new DeterministicWeightInit(factory.LinearAlgebraProvider));
                try { add(); }
                finally { factory.PopPropertyStack(); }
            }

            var trainingEngine = factory.CreateTrainingEngine(source, factory.ErrorMetric.CreateCategoricalCrossEntropy(Vocab));
            var builder = factory.Connect(trainingEngine);
            WithFreshInit(() => builder.AddFeedForward(DModel, "embed"));
            WithFreshInit(() => builder.AddPositionalEmbedding(Block, "pos"));
            WithFreshInit(() => builder.AddTransformerBlock(Heads, 4, causal: true, blockSize, name: "block"));
            WithFreshInit(() => builder.AddFeedForward(Vocab, "unembed"));
            builder.Add(factory.SoftMaxActivation("softmax"));
            builder.AddBackpropagation();

            var executionEngine = factory.CreateExecutionEngine(trainingEngine.Graph);
            var rows = new List<IReadOnlyVector<float>>();
            await foreach (var result in executionEngine.Execute(source, batchSize))
                rows.AddRange(result.Output);
            rows.Should().NotBeEmpty();
            return rows.ToArray();
        }

        [Fact]
        public async Task StackedSamplesAreIsolatedThroughRealEngine()
        {
            var lap = _context.LinearAlgebraProvider;
            // Two samples with different token patterns: sample A cycles 0,1,2,3; sample B cycles
            // 4,5,6,7. If B could attend to A the stacked outputs would move measurably.
            var sampleA = OneHot(lap, r => r);
            var sampleB = OneHot(lap, r => 4 + r);

            var alone = await RunEngine([sampleA], blockSize: Block, batchSize: 1);
            var stacked = await RunEngine([sampleA, sampleB], blockSize: Block, batchSize: 2);

            alone.Should().HaveCount((int)Block);
            stacked.Should().HaveCount(2 * (int)Block);
            // The stacked run feeds [A, B] in request order; A is the first Block rows.
            for (uint i = 0; i < Block; i++)
                for (uint j = 0; j < Vocab; j++)
                    alone[i][j].Should().BeApproximately(stacked[i][j], 1e-5f,
                        $"sample A row {i} must be identical alone vs stacked through the real engine");

            // Control: blockSize 0 through the real engine must leak — B's rows in the stacked run
            // differ from B run alone — proving the isolation above comes from blockSize, not from
            // the engine silently splitting batches.
            var aloneB = await RunEngine([sampleB], blockSize: 0, batchSize: 1);
            var stackedB = await RunEngine([sampleA, sampleB], blockSize: 0, batchSize: 2);
            float maxDiff = 0;
            for (uint i = 0; i < Block; i++)
                for (uint j = 0; j < Vocab; j++)
                    maxDiff = Math.Max(maxDiff, Math.Abs(aloneB[i][j] - stackedB[Block + i][j]));
            maxDiff.Should().BeGreaterThan(1e-5f,
                $"without blockSize the second sample must attend to the first through the real engine (max diff {maxDiff:G6})");
        }
    }
}
