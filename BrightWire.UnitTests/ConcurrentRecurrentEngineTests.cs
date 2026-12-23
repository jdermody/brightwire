using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.DataSource;
using BrightWire.UnitTests.Helper;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Bidirectional SimpleRecurrent graph (the POS topology) run by two engines on
    /// distinct contexts concurrently; outputs must be bit-identical to a serial run.
    /// </summary>
    public class ConcurrentRecurrentEngineTests : UnitTestBase
    {
        const uint InputSize = 8;
        const uint Hidden = 16;
        const uint Vocab = 8;

        static IMatrix<float>[] Sentences(LinearAlgebraProvider<float> lap, params uint[] lengths)
            => lengths.Select(len => lap.CreateMatrix(len, InputSize, (r, c) => (float)Math.Sin(r * 0.7 + c * 1.3 + len * 0.11))).ToArray();

        async Task<float[]> RunEngine(BrightDataContext context, IMatrix<float>[] sentences, uint batchSize = 512)
        {
            var lap = context.LinearAlgebraProvider;
            var source = new SequentialDataSource(lap, sentences);
            var factory = new GraphFactory(lap);

            void WithFreshInit(Action add)
            {
                factory.PushPropertySet(ps => ps.WeightInitialisation = new DeterministicWeightInit(factory.LinearAlgebraProvider));
                try { add(); }
                finally { factory.PopPropertyStack(); }
            }

            var trainingEngine = factory.CreateTrainingEngine(source, factory.ErrorMetric.OneHotEncoding);
            var forward = factory.Connect(trainingEngine);
            WithFreshInit(() => forward.AddSimpleRecurrent(factory.LeakyReluActivation(), Hidden, "forward"));
            var reverse = factory.Connect(trainingEngine);
            reverse.ReverseSequence();
            WithFreshInit(() => reverse.AddSimpleRecurrent(factory.LeakyReluActivation(), Hidden, "backward"));
            factory.BidirectionalJoin(forward, reverse)
                .AddFeedForward(Vocab, "joined")
                .Add(factory.SoftMaxActivation("softmax"))
                .AddBackpropagation();

            var executionEngine = factory.CreateExecutionEngine(trainingEngine.Graph);
            var rows = new List<IReadOnlyVector<float>>();
            await foreach (var result in executionEngine.Execute(source, batchSize: batchSize))
                rows.AddRange(result.Output);
            return rows.SelectMany(r => r.ToArray()).ToArray();
        }

        [Fact]
        public async Task ParallelRecurrentEngines_BatchSize1_ProduceBitIdenticalResultsToSerial()
        {
            var lengths = Enumerable.Range(0, 200).Select(i => (uint)(5 + (i * 7) % 36)).ToArray();
            var expected = await RunEngine(_context, Sentences(_context.LinearAlgebraProvider, lengths), batchSize: 1);

            using var ctxA = new BrightDataContext(null, 0);
            using var ctxB = new BrightDataContext(null, 0);
            float[]? a = null, b = null;
            await Task.WhenAll(
                Task.Run(async () => a = await RunEngine(ctxA, Sentences(ctxA.LinearAlgebraProvider, lengths), batchSize: 1)),
                Task.Run(async () => b = await RunEngine(ctxB, Sentences(ctxB.LinearAlgebraProvider, lengths), batchSize: 1)));

            Assert.Equal(expected, a!);
            Assert.Equal(expected, b!);
        }

        [Fact]
        public async Task ParallelReverseOnlyEngines_ProduceBitIdenticalResultsToSerial()
        {
            var lengths = Enumerable.Range(0, 200).Select(i => (uint)(5 + (i * 7) % 36)).ToArray();
            var expected = await RunReverseOnly(_context, Sentences(_context.LinearAlgebraProvider, lengths));

            using var ctxA = new BrightDataContext(null, 0);
            using var ctxB = new BrightDataContext(null, 0);
            float[]? a = null, b = null;
            await Task.WhenAll(
                Task.Run(async () => a = await RunReverseOnly(ctxA, Sentences(ctxA.LinearAlgebraProvider, lengths))),
                Task.Run(async () => b = await RunReverseOnly(ctxB, Sentences(ctxB.LinearAlgebraProvider, lengths))));

            Assert.Equal(expected, a!);
            Assert.Equal(expected, b!);
        }

        async Task<float[]> RunReverseOnly(BrightDataContext context, IMatrix<float>[] sentences)
        {
            var lap = context.LinearAlgebraProvider;
            var source = new SequentialDataSource(lap, sentences);
            var factory = new GraphFactory(lap);
            void WithFreshInit(Action add)
            {
                factory.PushPropertySet(ps => ps.WeightInitialisation = new DeterministicWeightInit(factory.LinearAlgebraProvider));
                try { add(); }
                finally { factory.PopPropertyStack(); }
            }
            var trainingEngine = factory.CreateTrainingEngine(source, factory.ErrorMetric.OneHotEncoding);
            var builder = factory.Connect(trainingEngine);
            builder.ReverseSequence();
            WithFreshInit(() => builder.AddSimpleRecurrent(factory.LeakyReluActivation(), Hidden, "backward"));
            builder.AddFeedForward(Vocab, "joined")
                .Add(factory.SoftMaxActivation("softmax"))
                .AddBackpropagation();
            var executionEngine = factory.CreateExecutionEngine(trainingEngine.Graph);
            var rows = new List<IReadOnlyVector<float>>();
            await foreach (var result in executionEngine.Execute(source, batchSize: 512))
                rows.AddRange(result.Output);
            return rows.SelectMany(r => r.ToArray()).ToArray();
        }

        [Fact]
        public async Task ParallelSingleRecurrentEngines_ProduceBitIdenticalResultsToSerial()
        {
            var lengths = Enumerable.Range(0, 200).Select(i => (uint)(5 + (i * 7) % 36)).ToArray();
            var expected = await RunSingleRecurrent(_context, Sentences(_context.LinearAlgebraProvider, lengths));

            using var ctxA = new BrightDataContext(null, 0);
            using var ctxB = new BrightDataContext(null, 0);
            float[]? a = null, b = null;
            await Task.WhenAll(
                Task.Run(async () => a = await RunSingleRecurrent(ctxA, Sentences(ctxA.LinearAlgebraProvider, lengths))),
                Task.Run(async () => b = await RunSingleRecurrent(ctxB, Sentences(ctxB.LinearAlgebraProvider, lengths))));

            Assert.Equal(expected, a!);
            Assert.Equal(expected, b!);
        }

        async Task<float[]> RunSingleRecurrent(BrightDataContext context, IMatrix<float>[] sentences)
        {
            var lap = context.LinearAlgebraProvider;
            var source = new SequentialDataSource(lap, sentences);
            var factory = new GraphFactory(lap);
            void WithFreshInit(Action add)
            {
                factory.PushPropertySet(ps => ps.WeightInitialisation = new DeterministicWeightInit(factory.LinearAlgebraProvider));
                try { add(); }
                finally { factory.PopPropertyStack(); }
            }
            var trainingEngine = factory.CreateTrainingEngine(source, factory.ErrorMetric.OneHotEncoding);
            var builder = factory.Connect(trainingEngine);
            WithFreshInit(() => builder.AddSimpleRecurrent(factory.LeakyReluActivation(), Hidden, "forward"));
            builder.AddFeedForward(Vocab, "joined")
                .Add(factory.SoftMaxActivation("softmax"))
                .AddBackpropagation();
            var executionEngine = factory.CreateExecutionEngine(trainingEngine.Graph);
            var rows = new List<IReadOnlyVector<float>>();
            await foreach (var result in executionEngine.Execute(source, batchSize: 512))
                rows.AddRange(result.Output);
            return rows.SelectMany(r => r.ToArray()).ToArray();
        }

        [Fact]
        public async Task SerialRecurrentEngines_Batch512_AreDeterministic()
        {
            var lengths = Enumerable.Range(0, 200).Select(i => (uint)(5 + (i * 7) % 36)).ToArray();
            var first = await RunEngine(_context, Sentences(_context.LinearAlgebraProvider, lengths));
            using var ctxB = new BrightDataContext(null, 0);
            var second = await RunEngine(ctxB, Sentences(ctxB.LinearAlgebraProvider, lengths));
            Assert.Equal(first, second);
        }

        [Fact]
        public async Task ParallelRecurrentEngines_ProduceBitIdenticalResultsToSerial()
        {
            BrightData.LinearAlgebra.Segments.ArrayPoolTensorSegment<float>.ResetUnderflowCount();
            var lengths = Enumerable.Range(0, 200).Select(i => (uint)(5 + (i * 7) % 36)).ToArray();
            var expected = await RunEngine(_context, Sentences(_context.LinearAlgebraProvider, lengths));

            using var ctxA = new BrightDataContext(null, 0);
            using var ctxB = new BrightDataContext(null, 0);
            using var ctxC = new BrightDataContext(null, 0);
            using var ctxD = new BrightDataContext(null, 0);
            float[]? a = null, b = null, c = null, d = null;
            await Task.WhenAll(
                Task.Run(async () => a = await RunEngine(ctxA, Sentences(ctxA.LinearAlgebraProvider, lengths))),
                Task.Run(async () => b = await RunEngine(ctxB, Sentences(ctxB.LinearAlgebraProvider, lengths))),
                Task.Run(async () => c = await RunEngine(ctxC, Sentences(ctxC.LinearAlgebraProvider, lengths))),
                Task.Run(async () => d = await RunEngine(ctxD, Sentences(ctxD.LinearAlgebraProvider, lengths))));

            // Diagnose: is the parallel result a permutation of the serial one, or are values changed?
            var sortedExpected = expected.OrderBy(x => x).ToArray();
            var sortedA = a!.OrderBy(x => x).ToArray();
            Assert.Equal(sortedExpected, sortedA);
            Assert.Equal(expected, a!);
        }
    }
}
