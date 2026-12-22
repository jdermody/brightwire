using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using BrightData;
using BrightData.LinearAlgebra;
using BrightWire.ExecutionGraph.Helper;

namespace BrightWire.ExecutionGraph.Engine.Helper
{
    /// <summary>
    /// Graph engine execution context
    /// </summary>
    /// <remarks>
    /// Constructor
    /// </remarks>
    /// <param name="graphEngine">Graph engine</param>
    /// <param name="wantInputInExecutionResults">True to save the graph input in the execution results</param>
    public class GraphExecutionContext(IGraphEngine graphEngine, bool wantInputInExecutionResults = false) : IHaveLinearAlgebraProvider<float>, IDisposable
    {
        class AdditionalBatch(MiniBatch batch, IGraphData data, Action<IGraphContext, IGraphData> start, Action<IGraphContext[]> end)
        {
            public MiniBatch Batch { get; } = batch;
            public IGraphData Data { get; } = data;
            public Action<IGraphContext, IGraphData> Start { get; } = start;
            public Action<IGraphContext[]> End { get; } = end;
        }
        readonly ICreateGraphContext _createGraphContext = graphEngine;
        readonly ConcurrentQueue<IGraphOperation> _operationList = new();
        readonly ConcurrentDictionary<string, IMatrix<float>> _memory = new();
        readonly ConcurrentDictionary<MiniBatch.Sequence, Action<IGraphContext>> _continuationTable = new();
        readonly ConcurrentStack<AdditionalBatch> _additionalBatches = new();

        /// <inheritdoc />
        public void Dispose()
        {
            foreach (var item in _memory)
                item.Value.Dispose();
            _memory.Clear();
        }

        /// <inheritdoc />
        public LinearAlgebraProvider<float> LinearAlgebraProvider { get; } = graphEngine.LinearAlgebraProvider;

        /// <summary>
        /// Adds graph operations to the queue
        /// </summary>
        /// <param name="operations"></param>
        public void Add(IEnumerable<IGraphOperation> operations)
        {
            foreach (var item in operations)
                _operationList.Enqueue(item);
        }

        /// <summary>
        /// Registers a continuation that will be executed after the current sequence has been processed in full
        /// </summary>
        /// <param name="sequence"></param>
        /// <param name="callback"></param>
        public void RegisterContinuation(MiniBatch.Sequence sequence, Action<IGraphContext> callback) => _continuationTable[sequence] = callback;

        /// <summary>
        /// Registers an additional mini batch to execute after the current mini batch has completed
        /// </summary>
        /// <param name="miniBatch">Mini batch to execute</param>
        /// <param name="data">Initial data</param>
        /// <param name="start">Callback when starting the batch</param>
        /// <param name="end">Callback when ending the batch</param>
        public void RegisterAdditionalMiniBatch(MiniBatch miniBatch, IGraphData data, Action<IGraphContext, IGraphData> start, Action<IGraphContext[]> end) => _additionalBatches.Push(new(miniBatch, data, start, end));

        /// <summary>
        /// Count of remaining operations in queue
        /// </summary>
        public int RemainingOperationCount => _operationList.Count;

        /// <summary>
        /// True if there are registered continuations or additional mini batches that still need to execute
        /// </summary>
        public bool HasContinuations => _continuationTable.Any() || _additionalBatches.Any();

        /// <summary>
        /// True if the input to the graph will be stored in the execution results
        /// </summary>
        public bool WantInputInExecutionResults { get; } = wantInputInExecutionResults;

        /// <summary>
        /// Checks if execution should continue from a remaining continuation
        /// </summary>
        /// <param name="context"></param>
        public void Continue(IGraphContext context)
        {
            if(_continuationTable.TryRemove(context.BatchSequence, out var callback))
                callback(context);
        }

        /// <summary>
        /// Executes any additional mini batches
        /// </summary>
        /// <param name="learningContext"></param>
        /// <returns></returns>
        public IEnumerable<(IGraphContext Context, Action<IGraphContext[]> Callback)> ExecuteAdditionalMiniBatch(ILearningContext? learningContext)
        {
            while (_additionalBatches.TryPop(out var item)) {
                MiniBatch.Sequence? prev = null;

                while (item.Batch.GetNextSequence() is { } sequence) {
                    var context = _createGraphContext.Create(this, sequence, learningContext);
                    IGraphData? state;

                    // otherwise take the hidden state of the last encoder
                    if (prev?.GraphContext != null) {
                        var previousState = prev.GraphContext.GetData("hidden-forward");
                        state = previousState.LastOrDefault().Data
                            ?? throw new KeyNotFoundException("No 'hidden-forward' data was stored by the encoder for the previous sequence; cannot continue the additional mini-batch.");
                    }

                    // otherwise take the context
                    else
                        state = item.Data;

                    item.Start(context, state);
                    yield return (context, item.End);
                    prev = sequence;
                }
            }
        }

        /// <summary>
        /// Checks if a named memory slot is in use
        /// </summary>
        /// <param name="index"></param>
        /// <returns></returns>
        public bool HasMemory(string index) => _memory.ContainsKey(index);

        /// <summary>
        /// Returns a named memory slot
        /// </summary>
        /// <param name="index"></param>
        /// <returns></returns>
        /// <exception cref="Exception"></exception>
        public IMatrix<float> GetMemory(string index)
        {
            // hand back a freshly created, scope-tracked copy of the stored (graph-owned) state.
            // The step owns this copy and it is released when the step's scope pops, so the stored
            // state is never mutated or freed prematurely, and repeated reads are safe.
            if (_memory.TryGetValue(index, out var stored))
                return stored.Clone();
            throw new KeyNotFoundException($"Memory not found: {index}");
        }

        /// <summary>
        /// Pops the next pending graph operation (if any)
        /// </summary>
        /// <returns></returns>
        public IGraphOperation? GetNextOperation()
        {
            if (_operationList.TryDequeue(out var ret))
                return ret;
            return null;
        }

        /// <summary>
        /// Removes any operations that are still queued (e.g. after a cancelled epoch) so they are not
        /// reprocessed by a later run (D6).
        /// </summary>
        public void ClearPendingOperations() => _operationList.Clear();

        /// <summary>
        /// Sets a named memory slot
        /// </summary>
        /// <param name="index"></param>
        /// <param name="memory"></param>
        public void SetMemory(string index, IMatrix<float>? memory)
        {
            // ownership model: the persistent (recurrent) state is stored as a graph-owned copy that is
            // detached from scope tracking so it survives the per-step scope pop; the caller's matrix is
            // left to its own scope (it may still be referenced live, e.g. inside a backprop closure).
            if (memory is null) {
                if (_memory.TryRemove(index, out var temp))
                    temp.Dispose();
            } else {
                var previous = _memory.TryGetValue(index, out var existing) ? existing : null;
                var stored = memory.Clone();
                LinearAlgebraProvider.DetachFromScope(stored);
                previous?.Dispose();
                _memory[index] = stored;
            }
        }
    }
}
