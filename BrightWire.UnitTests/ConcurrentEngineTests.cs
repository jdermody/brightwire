using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Helper;
using BrightWire.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Two independently-built engines on distinct contexts run the same deterministic
    /// transformer graph concurrently; outputs must be bit-identical to a serial run.
    /// </summary>
    public class ConcurrentEngineTests : UnitTestBase
    {
        const uint Block = 16;
        const uint Vocab = 16;
        const uint DModel = 32;
        const uint Heads = 2;

        sealed class BlockDataSource(IMatrix<float>[] input, LinearAlgebraProvider<float> lap) : IDataSource
        {
            readonly LinearAlgebraProvider<float> _lap = lap;
            public uint InputSize => input[0].ColumnCount;
            public uint? OutputSize => input[0].ColumnCount;
            public uint RowCount => (uint)input.Length;
            public BrightData.Buffer.Vectorisation.VectorisationModel? InputVectoriser => null;
            public BrightData.Buffer.Vectorisation.VectorisationModel? OutputVectoriser => null;
            public IDataSource CloneWith(IDataTable dataTable) => throw new NotImplementedException();
            public Task<MiniBatch> Get(uint[] rows)
            {
                var count = rows.Length;
                var totalRows = (uint)(count * input[0].RowCount);
                var inputMatrix = _lap.CreateMatrix(totalRows, InputSize, (i, j) => input[rows[i / Block]][i % Block, j]);
                return Task.FromResult(new MiniBatch(rows, this, inputMatrix.AsGraphData(), null, false, MiniBatchSequenceType.Standard, 0));
            }
            public uint[][] GetSequentialBatches() => [input.Select((_, i) => (uint)i).ToArray()];
        }

        static IMatrix<float> OneHot(LinearAlgebraProvider<float> lap, Func<uint, uint> classForRow)
            => lap.CreateMatrix(Block, Vocab, (r, c) => c == classForRow(r) ? 1f : 0f);

        async Task<float[]> RunEngine(BrightDataContext context, IMatrix<float>[] samples)
        {
            var lap = context.LinearAlgebraProvider;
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
            WithFreshInit(() => builder.AddTransformerBlock(Heads, 4, causal: true, Block, name: "block"));
            WithFreshInit(() => builder.AddFeedForward(Vocab, "unembed"));
            builder.Add(factory.SoftMaxActivation("softmax"));
            builder.AddBackpropagation();

            var executionEngine = factory.CreateExecutionEngine(trainingEngine.Graph);
            var rows = new List<IReadOnlyVector<float>>();
            await foreach (var result in executionEngine.Execute(source, batchSize: 512))
                rows.AddRange(result.Output);
            return rows.SelectMany(r => r.ToArray()).ToArray();
        }

        [Fact]
        public async Task ParallelEngines_SharedDataSource_ProduceBitIdenticalResultsToSerial()
        {
            var samplesA = OneHot(_context.LinearAlgebraProvider, r => r);
            var samplesB = OneHot(_context.LinearAlgebraProvider, r => (r * 3 + 1) % Vocab);
            var sharedSource = new BlockDataSource([samplesA, samplesB], _context.LinearAlgebraProvider);

            var expected = await RunEngineWithSource(_context, sharedSource);

            using var ctxA = new BrightDataContext(null, 0);
            using var ctxB = new BrightDataContext(null, 0);
            float[]? a = null, b = null;
            await Task.WhenAll(
                Task.Run(async () => a = await RunEngineWithSource(ctxA, sharedSource)),
                Task.Run(async () => b = await RunEngineWithSource(ctxB, sharedSource)));

            Assert.Equal(expected, a!);
            Assert.Equal(expected, b!);
        }

        async Task<float[]> RunEngineWithSource(BrightDataContext context, BlockDataSource source)
        {
            var factory = new GraphFactory(context.LinearAlgebraProvider);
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
            WithFreshInit(() => builder.AddTransformerBlock(Heads, 4, causal: true, Block, name: "block"));
            WithFreshInit(() => builder.AddFeedForward(Vocab, "unembed"));
            builder.Add(factory.SoftMaxActivation("softmax"));
            builder.AddBackpropagation();
            var executionEngine = factory.CreateExecutionEngine(trainingEngine.Graph);
            var rows = new List<IReadOnlyVector<float>>();
            await foreach (var result in executionEngine.Execute(source, batchSize: 512))
                rows.AddRange(result.Output);
            return rows.SelectMany(r => r.ToArray()).ToArray();
        }

        [Fact]
        public async Task ParallelEngines_ProduceBitIdenticalResultsToSerial()
        {
            var samplesA = OneHot(_context.LinearAlgebraProvider, r => r);
            var samplesB = OneHot(_context.LinearAlgebraProvider, r => (r * 3 + 1) % Vocab);
            var samples = new[] { samplesA, samplesB };

            var expected = await RunEngine(_context, samples);

            using var ctxA = new BrightDataContext(null, 0);
            using var ctxB = new BrightDataContext(null, 0);
            // Rebuild samples against each worker's own provider so no matrix is shared.
            var samplesA2 = OneHot(ctxA.LinearAlgebraProvider, r => r);
            var samplesB2 = OneHot(ctxA.LinearAlgebraProvider, r => (r * 3 + 1) % Vocab);
            var samplesA3 = OneHot(ctxB.LinearAlgebraProvider, r => r);
            var samplesB3 = OneHot(ctxB.LinearAlgebraProvider, r => (r * 3 + 1) % Vocab);

            float[]? a = null, b = null;
            await Task.WhenAll(
                Task.Run(async () => a = await RunEngine(ctxA, [samplesA2, samplesB2])),
                Task.Run(async () => b = await RunEngine(ctxB, [samplesA3, samplesB3])));

            Assert.Equal(expected, a!);
            Assert.Equal(expected, b!);
        }
    }
}
