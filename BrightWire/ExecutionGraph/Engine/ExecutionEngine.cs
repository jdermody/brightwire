using System.Collections.Generic;
using System.Linq;
using BrightWire.ExecutionGraph.Helper;
using BrightWire.ExecutionGraph.Engine.Helper;
using BrightWire.Models;
using System;
using System.Runtime.CompilerServices;
using System.Threading;
using BrightData;
using BrightData.LinearAlgebra;
using BrightWire.ExecutionGraph.Node;

namespace BrightWire.ExecutionGraph.Engine
{
	/// <summary>
	/// Executes (without training) graphs.
	/// Single-use / not thread-safe: <see cref="DataSource"/> is transient state set for the
	/// duration of an <see cref="Execute(IDataSource, uint, Action{float}?, bool, CancellationToken)"/>
	/// (or single-row) call and cleared afterwards, and concurrent calls on one instance race.
	/// Create a new engine per concurrent run.
	/// </summary>
    internal class ExecutionEngine : IGraphExecutionEngine
    {
        readonly GraphBatchProcessor.Hooks _hooks;

        public ExecutionEngine(LinearAlgebraProvider<float> lap, ExecutionGraphModel graph, NodeBase start)
        {
            LinearAlgebraProvider = lap;
            Graph = graph;
            Start = start;
            _hooks = new GraphBatchProcessor.Hooks(
                (ctx, seq, _) => new ExecutionGraphSequenceContext(ctx, seq),
                (node, seq, context) => node.Forward(GraphData.Null, context));
        }

        public NodeBase Start { get; }
        public ExecutionGraphModel Graph { get; }
        public IDataSource? DataSource { get; private set; } = null;
		public LinearAlgebraProvider<float> LinearAlgebraProvider { get; }

        public ExecutionGraphSequenceContext CreateContext(GraphExecutionContext executionContext, MiniBatch.Sequence sequence) => new(executionContext, sequence);

        public GraphExecutionContext CreateExecutionContext() => new(this);

        public async IAsyncEnumerable<ExecutionResult> Execute(IDataSource dataSource, uint batchSize = 128, Action<float>? batchCompleteCallback = null, bool wantInputInExecutionResults = false, [EnumeratorCancellation] CancellationToken ct = default)
        {
            LinearAlgebraProvider.PushScope();
            try {
                DataSource = dataSource;
                var provider = new MiniBatchProvider(dataSource, null);
                using var executionContext = new GraphExecutionContext(this, wantInputInExecutionResults);
                // ReSharper disable once AccessToDisposedClosure
                executionContext.Add(provider.GetMiniBatches(batchSize));

                await foreach (var result in GraphBatchProcessor.ExecuteBatchLoop(LinearAlgebraProvider, executionContext, _hooks, Start, batchCompleteCallback, ct))
                    yield return result;
            } finally {
                LinearAlgebraProvider.PopScope();
                DataSource = null;
            }
        }

        public async IAsyncEnumerable<ExecutionResult> Execute(float[] input, [EnumeratorCancellation] CancellationToken ct = default)
        {
            LinearAlgebraProvider.PushScope();
            try {
                DataSource = new SingleRowDataSource(input, LinearAlgebraProvider, false, MiniBatchSequenceType.Standard, 0);
                var provider = new MiniBatchProvider(DataSource, null);
                using var executionContext = new GraphExecutionContext(this);
                executionContext.Add(provider.GetMiniBatches(1));

                while (executionContext.GetNextOperation() is { } operation && !ct.IsCancellationRequested)
                    await foreach (var result in ProcessSingleOperation(executionContext, operation, ct))
                        yield return result;
            } finally {
                LinearAlgebraProvider.PopScope();
                DataSource = null;
            }
        }

        public async IAsyncEnumerable<ExecutionResult> ExecuteSequential(float[][] input, [EnumeratorCancellation] CancellationToken ct = default)
        {
            LinearAlgebraProvider.PushScope();
            try {
                DataSource = new SequentialRowDataSource(input, LinearAlgebraProvider);
                var provider = new MiniBatchProvider(DataSource, null);
                using var executionContext = new GraphExecutionContext(this);
                executionContext.Add(provider.GetMiniBatches(1));

                while (executionContext.GetNextOperation() is { } operation && !ct.IsCancellationRequested)
                    await foreach (var result in ProcessSingleOperation(executionContext, operation, ct))
                        yield return result;
            } finally {
                LinearAlgebraProvider.PopScope();
                DataSource = null;
            }
        }

        public async IAsyncEnumerable<ExecutionResult> ExecuteSingleSequentialStep(GraphExecutionContext executionContext, uint sequenceIndex, float[] input, MiniBatchSequenceType sequenceType, [EnumeratorCancellation] CancellationToken ct = default)
        {
            LinearAlgebraProvider.PushScope();
            try {
                DataSource = new SingleRowDataSource(input, LinearAlgebraProvider, true, sequenceType, sequenceIndex);
                var provider = new MiniBatchProvider(DataSource, LinearAlgebraProvider.Context.Random);
                executionContext.Add(provider.GetMiniBatches(1));

                while (executionContext.GetNextOperation() is { } operation && !ct.IsCancellationRequested)
                    await foreach (var result in ProcessSingleOperation(executionContext, operation, ct))
                        yield return result;
            } finally {
                LinearAlgebraProvider.PopScope();
                DataSource = null;
            }
        }

        // Shared single-operation path: one scope per operation, and every context is
        // disposed in a finally around its yield, so a consumer that stops early (break /
        // iterator disposal) cannot leak it. No contexts are produced on cancellation or
        // when the operation yields nothing, instead of throwing from .First().
        async IAsyncEnumerable<ExecutionResult> ProcessSingleOperation(GraphExecutionContext executionContext, IGraphOperation operation, [EnumeratorCancellation] CancellationToken ct)
        {
            LinearAlgebraProvider.PushScope();
            try {
                await foreach (var context in ProcessOperation(executionContext, operation, ct)) {
                    try {
                        yield return context.Results.Single();
                    } finally {
                        context.Dispose();
                    }
                }
            } finally {
                LinearAlgebraProvider.PopScope();
            }
        }

        async IAsyncEnumerable<IGraphContext> ProcessOperation(GraphExecutionContext executionContext, IGraphOperation operation, [EnumeratorCancellation] CancellationToken ct = default)
        {
            await foreach (var context in GraphBatchProcessor.ProcessOperation(executionContext, operation, _hooks, Start, ct))
                yield return context;
        }

        IGraphContext ICreateGraphContext.Create(GraphExecutionContext executionContext, MiniBatch.Sequence sequence, ILearningContext? learningContext) => CreateContext(executionContext, sequence);
    }
}
