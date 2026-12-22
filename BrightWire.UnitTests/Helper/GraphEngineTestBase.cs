using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Engine;
using BrightWire.ExecutionGraph.Node;
using BrightWire.Models;

namespace BrightWire.UnitTests.Helper
{
    /// <summary>
    /// Base for tests that drive real engines over a tiny graph and a small vector data source so that
    /// batch loops, early break, cancellation and scope balance can be exercised end-to-end. Subclasses get
    /// a ready-made inference graph + execution engine plus helpers to run <c>Execute</c> and to read the
    /// linear-algebra scope depth (for leak assertions, via the test-only <c>ScopeDepth</c> hook).
    /// </summary>
    public abstract class GraphEngineTestBase : CpuBase
    {
        protected const uint InputSize = 3;
        protected const uint Rows = 4;
        protected const uint Hidden = 2;

        protected GraphFactory Factory { get; }
        protected ExecutionGraphModel Model { get; }
        protected IGraphExecutionEngine Engine { get; }
        protected IDataSource Data { get; }
        protected int BaselineScopeDepth { get; }

        protected GraphEngineTestBase()
        {
            Factory = new GraphFactory(_cpu);
            Data = CreateVectorDataSource();

            // build a tiny inference graph: input -> feed forward -> sigmoid -> backpropagation.
            // The Backpropagate action records the forward signal into context.Data, which is what the
            // execution engine surfaces as results (in inference mode no target is required).
            var trainingEngine = Factory.CreateTrainingEngine(Data, Factory.ErrorMetric.Quadratic);
            Factory.Connect(trainingEngine)
                .AddFeedForward(Hidden)
                .Add(Factory.SigmoidActivation())
                .AddBackpropagation();
            Model = trainingEngine.Graph;
            Engine = Factory.CreateExecutionEngine(Model);

            BaselineScopeDepth = _cpu.ScopeDepth;
        }

        /// <summary>
        /// The current linear-algebra scope depth (for scope-leak / balance assertions).
        /// </summary>
        protected int ScopeDepth => _cpu.ScopeDepth;

        protected IDataSource CreateVectorDataSource()
        {
            var vectors = new IVector<float>[Rows];
            for (uint r = 0; r < Rows; r++)
                vectors[r] = _cpu.CreateVector(InputSize, j => (float)((r + 1) * (j + 1)) / 10f);
            return Factory.CreateDataSource(vectors);
        }

        /// <summary>Runs the full execute loop to completion and returns every result produced.</summary>
        protected async Task<List<ExecutionResult>> RunExecuteAsync(uint batchSize = 2, CancellationToken ct = default)
        {
            var results = new List<ExecutionResult>();
            await foreach (var result in Engine.Execute(Data, batchSize, null, false, ct))
                results.Add(result);
            return results;
        }

        /// <summary>Starts the execute loop and consumes only the first result (early break).</summary>
        protected async Task RunExecuteTakeFirstAsync(uint batchSize = 2)
        {
            var enumerator = Engine.Execute(Data, batchSize, null, false).GetAsyncEnumerator();
            try
            {
                await enumerator.MoveNextAsync();
            }
            finally
            {
                await enumerator.DisposeAsync();
            }
        }

        /// <summary>Runs the execute loop with an already-cancelled token (cancellation path) and returns the results produced.</summary>
        protected async Task<int> RunExecuteCancelledAsync(uint batchSize = 2)
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var count = 0;
            await foreach (var _ in Engine.Execute(Data, batchSize, null, false, cts.Token))
                count++;
            return count;
        }
    }
}