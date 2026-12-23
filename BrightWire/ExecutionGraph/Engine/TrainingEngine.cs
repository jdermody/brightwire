using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BrightData;
using BrightData.LinearAlgebra;
using BrightWire.ExecutionGraph.Engine.Helper;
using BrightWire.ExecutionGraph.Helper;
using BrightWire.ExecutionGraph.Node;
using BrightWire.ExecutionGraph.Node.Input;
using BrightWire.Models;

namespace BrightWire.ExecutionGraph.Engine
{
    /// <summary>
    /// Trains a graph. Single-use / not thread-safe: <see cref="DataSource"/> is the fixed
    /// training source supplied to the constructor (never mutated by <see cref="Execute(IDataSource, uint, Action{float}?, CancellationToken)"/>),
    /// while <see cref="Start"/> and the last test error are mutable instance state, so
    /// concurrent Train/Execute/Test calls on one instance race. Create a new engine per run.
    /// </summary>
    class TrainingEngine : IGraphTrainingEngine
    {
        readonly GraphFactory _factory;
        readonly GraphBatchProcessor.Hooks _hooks;
        float? _lastTestError = null;
        readonly InputFeeder _start;

        public TrainingEngine(GraphFactory factory, IDataSource dataSource, IErrorMetric errorMetric)
        {
            _factory = factory;
            DataSource = dataSource;
            LinearAlgebraProvider = factory.LinearAlgebraProvider;
            LearningContext = new LearningContext(factory, errorMetric);
            Start = _start = new InputFeeder(0, "engine-input-feeder");
            _hooks = new GraphBatchProcessor.Hooks(
                (ctx, seq, lc) => new TrainingGraphSequenceContext(lc, ctx, seq),
                (node, seq, context) => node.Forward(GraphData.Null, context));
        }

        public IGraphContext Create(GraphExecutionContext executionContext, MiniBatch.Sequence sequence, ILearningContext? learningContext)
        {
            return new TrainingGraphSequenceContext(learningContext, executionContext, sequence);
        }

        public void SetStartNode(NodeBase? startNode)
        {
            Start = startNode ?? _start;
        }

        public BrightDataContext Context => _factory.Context;
        public LinearAlgebraProvider<float> LinearAlgebraProvider { get; }
        public ExecutionGraphModel Graph => Start.GetGraph();
        public IDataSource DataSource { get; }
        public async IAsyncEnumerable<ExecutionResult> Execute(IDataSource dataSource, uint batchSize = 128, Action<float>? batchCompleteCallback = null, [EnumeratorCancellation] CancellationToken ct = default)
        {
            LinearAlgebraProvider.PushScope();
            try {
                var provider = new MiniBatchProvider(dataSource, null);
                using var executionContext = new GraphExecutionContext(this);
                executionContext.Add(provider.GetMiniBatches(batchSize));

                await foreach (var result in GraphBatchProcessor.ExecuteBatchLoop(LinearAlgebraProvider, executionContext, _hooks, Start, batchCompleteCallback, ct))
                    yield return result;
            } finally {
                LinearAlgebraProvider.PopScope();
            }
        }

        public NodeBase Start { get; private set; }

        public async Task Train(GraphExecutionContext executionContext, Action<float>? batchCompleteCallback = null, CancellationToken ct = default)
        {
            LinearAlgebraProvider.PushScope();
            LearningContext.StartEpoch();
            try {
                var provider = new MiniBatchProvider(DataSource, Context.Random);
                executionContext.Add(provider.GetMiniBatches(LearningContext.BatchSize));

                float operationCount = executionContext.RemainingOperationCount;
                var index = 0f;
                while (executionContext.GetNextOperation() is { } operation && !ct.IsCancellationRequested) {
                    LinearAlgebraProvider.PushScope();
                    try {
                        // Materialise manually (not ToListAsync) so contexts already produced
                        // when enumeration is cancelled / throws can still be disposed.
                        var contextList = new List<IGraphContext>();
                        try {
                            await foreach (var context in Train(executionContext, LearningContext, operation, ct))
                                contextList.Add(context);
                        } catch {
                            foreach (var context in contextList)
                                context.Dispose();
                            throw;
                        }
                        try {
                            LearningContext.ApplyUpdates();
                        } finally {
                            foreach (var context in contextList)
                                context.Dispose();
                        }
                    } finally {
                        LinearAlgebraProvider.PopScope();
                    }

                    if (batchCompleteCallback != null && operationCount > 0) {
                        var percentage = (++index) / operationCount;
                        batchCompleteCallback(percentage);
                    }
                }
            } finally {
                // on cancellation (or an exception mid-epoch) drop any operations still queued so a
                // subsequent Train does not silently reprocess stale mini-batches from the interrupted run.
                executionContext.ClearPendingOperations();
                LearningContext.EndEpoch();
                LinearAlgebraProvider.PopScope();
            }
        }

        async IAsyncEnumerable<IGraphContext> Train(GraphExecutionContext executionContext, ILearningContext? learningContext, IGraphOperation operation, [EnumeratorCancellation] CancellationToken ct)
        {
            var batch = await operation.GetMiniBatch();
            if (batch.IsSequential) {
                var contextTable = new Dictionary<MiniBatch.Sequence, IGraphContext>();
                while (batch.GetNextSequence() is { } curr && !ct.IsCancellationRequested) {
                    var context = Train(executionContext, learningContext, curr);
                    contextTable.Add(context.BatchSequence, context);
                }

                var additionalResults = new List<IGraphContext>();
                var hasContinuations = executionContext.HasContinuations;
                if (hasContinuations)
                    additionalResults.AddRange(Continue(batch, executionContext, sequence => contextTable[sequence], learningContext, ct));

                // When continuations ran, Continue already re-yields each original context
                // after Continue(); yielding the table here too would double-dispose it.
                if (!hasContinuations)
                    foreach (var item in contextTable)
                        yield return item.Value;

                foreach(var result in additionalResults)
                    yield return result;
            }
            else
                yield return Train(executionContext, learningContext, batch.CurrentSequence);
        }

        static IEnumerable<IGraphContext> Continue(MiniBatch batch, GraphExecutionContext executionContext, Func<MiniBatch.Sequence, IGraphContext> lookupContext, ILearningContext? learningContext, CancellationToken ct)
        {
            while (executionContext.HasContinuations && !ct.IsCancellationRequested) {
                var additionalContext = new List<(IGraphContext Context, Action<IGraphContext[]> OnEnd)>();
                foreach (var item in executionContext.ExecuteAdditionalMiniBatch(learningContext))
                    additionalContext.Add(item);

                // after all have executed...
                if (additionalContext.Any()) {
                    var groups = additionalContext.GroupBy(d => d.OnEnd);
                    foreach (var group in groups)
                        group.Key(group.Select(d => d.Context).ToArray());

                    foreach (var (context, _) in additionalContext)
                        yield return context;
                }

                batch.Reset();
                while (batch.GetNextSequence() is { } currentSequence) {
                    var context = lookupContext(currentSequence);
                    executionContext.Continue(context);
                    yield return context;
                }
            }
        }

        IGraphContext Train(GraphExecutionContext executionContext, ILearningContext? learningContext, MiniBatch.Sequence sequence)
        {
            var context = Create(executionContext, sequence, learningContext);
            Start.Forward(GraphData.Null, context);
            return context;
        }

        public async Task<bool> Test(IDataSource testDataSource, uint batchSize = 128, Action<float>? batchCompleteCallback = null, Action<float, bool, bool>? values = null)
        {
            static string Write(string name, float score, bool isPercentage)
		    {
			    if (isPercentage)
				    return $"{name}score: {score:P}";
			    return $"{name}error: {score:N4}";
		    }

            // stream-average the error incrementally (running sum + count) instead of
            // materialising every ExecutionResult for the whole test set in memory.
            var errorMetric = LearningContext.ErrorMetric;
            double errorSum = 0;
            uint errorCount = 0;
            await foreach (var result in Execute(testDataSource, batchSize, batchCompleteCallback)) {
                if (result.Target != null) {
                    errorSum += result.CalculateError(errorMetric);
                    ++errorCount;
                }
            }
            var testError = errorCount > 0 ? (float)(errorSum / errorCount) : 0;

            // A NaN error means the network has degenerated (e.g. through overflow): the loss
            // functions deliberately propagate NaNs rather than sanitising them, so this is the
            // detection point. Comparisons involving NaN are always false, so the improvement
            // logic below is skipped for NaN and the error history is left untouched.
            bool isNaN = float.IsNaN(testError);

            bool flag = !isNaN, isPercentage = errorMetric.DisplayAsPercentage;
            float? testErrorDelta = null;
            if (!isNaN) {
                if (_lastTestError.HasValue) {
                    testErrorDelta = testError - _lastTestError.Value;
                    if (isPercentage && _lastTestError.Value > testError)
                        flag = false;
                    else if (!isPercentage && _lastTestError.Value < testError)
                        flag = false;
                    else
                        _lastTestError = testError;
                } else
                    _lastTestError = testError;
            }

            var msg = new StringBuilder();
            values?.Invoke(testError, isPercentage, flag);
            if (LearningContext.CurrentEpoch == 0)
                msg.Append(Write("\rInitial ", testError, isPercentage));
            else {
                var testScore = Write("", testError, isPercentage);
                if (isNaN)
                    testScore += " (NaN - network degenerated? check the learning rate and data)";
                if (testErrorDelta.HasValue)
                    testScore += $" [{testErrorDelta.Value:N4}]";

                msg.Append($"\rEpoch {LearningContext.CurrentEpoch} - time: {LearningContext.EpochSeconds:N2}s; {testScore}");
                if (flag)
                    msg.Append("!!");
            }

            for (var i = msg.Length; i < 117; i++)
                msg.Append(' ');

            LearningContext.GraphFactory.Context.UserNotifications?.OnMessage(msg.ToString());
            return flag;
        }

        public ILearningContext LearningContext { get; }
        public void LoadParametersFrom(GraphFactory factory, ExecutionGraphModel graph)
        {
            ArgumentNullException.ThrowIfNull(factory);
            ArgumentNullException.ThrowIfNull(graph);
            if (ReferenceEquals(Start, _start))
                throw new InvalidOperationException("No start node has been set (call SetStartNode first); cannot resolve model nodes against the placeholder input feeder.");
            // index every node in the graph once (O(V)) so each model node resolves in O(1)
            // instead of triggering a full DFS (FindById/FindByName) per node - the previous O(N^2).
            var (byId, byName) = BuildNodeIndex();
            LoadParameters(factory, graph.InputNode, byId, byName);
            foreach (var node in graph.OtherNodes)
                LoadParameters(factory, node, byId, byName);
        }

        public IGraphExecutionEngine CreateExecutionEngine(ExecutionGraphModel? model)
        {
            return _factory.CreateExecutionEngine(model ?? Graph);
        }

        public void Reset()
        {
            _lastTestError = null;
            LearningContext.ResetEpoch();
        }

        (Dictionary<string, NodeBase>, Dictionary<string, NodeBase>) BuildNodeIndex()
        {
            var byId = new Dictionary<string, NodeBase>();
            var byName = new Dictionary<string, NodeBase>();
            var visited = new HashSet<NodeBase>();
            var stack = new Stack<NodeBase>();
            stack.Push(Start);
            while (stack.Count > 0) {
                var curr = stack.Pop();
                if (!visited.Add(curr))
                    continue;
                byId[curr.Id] = curr;
                if (!String.IsNullOrEmpty(curr.Name))
                    byName[curr.Name!] = curr;
                foreach (var wire in curr.Output)
                    stack.Push(wire.SendTo);
            }
            return (byId, byName);
        }

        void LoadParameters(GraphFactory factory, ExecutionGraphModel.Node nodeModel, Dictionary<string, NodeBase> byId, Dictionary<string, NodeBase> byName)
        {
            if (string.IsNullOrEmpty(nodeModel.Id) || !byId.TryGetValue(nodeModel.Id, out var node)) {
                if (string.IsNullOrEmpty(nodeModel.Name) || !byName.TryGetValue(nodeModel.Name, out node))
                    throw new KeyNotFoundException($"No node found for model node Id='{nodeModel.Id}' Name='{nodeModel.Name}'; ensure SetStartNode was called with the graph the model was serialised from, and that node ids/names match.");
            }
            node.LoadParameters(factory, nodeModel);
        }
    }
}
