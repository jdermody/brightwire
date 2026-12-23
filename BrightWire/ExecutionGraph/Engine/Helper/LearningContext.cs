using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BrightData;
using BrightWire.ExecutionGraph.Node;

namespace BrightWire.ExecutionGraph.Engine.Helper
{
    /// <summary>
    /// Graph engine learning context
    /// </summary>
    internal class LearningContext : ILearningContext
    {
        class NodeError(NodeBase node, NodeErrorType errorType, ITensor<float> error)
        {
            public NodeBase Node { get; } = node;
            public NodeErrorType ErrorType { get; } = errorType;
            public ITensor<float> Error { get; } = error;
        }

	    readonly Dictionary<uint, float> _learningRateSchedule = new();
        readonly Stack<(IGraphData? Data, Func<IGraphData?, IGraphData?> Callback)> _deferredBackpropagation = new();
        readonly List<NodeError> _nodeError = [];
        readonly HashSet<NodeBase> _updatesDisabled = [];
        readonly Stopwatch _timer = new();

        public LearningContext(GraphFactory graphFactory, IErrorMetric errorMetric)
        {
            GraphFactory = graphFactory;
            ErrorMetric = errorMetric;
            ResetEpoch();
        }

        public GraphFactory GraphFactory { get; }
        public void ResetEpoch()
        {
            CurrentEpoch = 0;
            RowCount = 0;
            _learningRateSchedule.Clear();  
        }

        public IErrorMetric ErrorMetric { get; }
	    public uint RowCount { get; private set; }
	    public uint CurrentEpoch { get; private set; }
	    public float LearningRate { get; set; }
	    //public float BatchLearningRate => LearningRate / BatchSize;
        public uint BatchSize { get; set; }
        public float GradientClipNorm { get; set; }
        public float WeightDecay { get; set; }
        public long EpochMilliseconds => _timer.ElapsedMilliseconds;
	    public double EpochSeconds => EpochMilliseconds / 1000.0;

        public void AddError(NodeErrorType errorType, NodeBase fromNode, ITensor<float> error)
        {
            if (!_updatesDisabled.Contains(fromNode))
                _nodeError.Add(new NodeError(fromNode, errorType, error));
        }

        public void ApplyUpdates()
        {
            if(_deferredBackpropagation.Any())
                BackpropagateThroughTime(null);
            
            // group on each node and updated combination and apply average error if multiple errors are defined
            try {
                if (GradientClipNorm > 0f && _nodeError.Count > 0) {
                    // Global-norm clipping over the mini-batch: the same scale for every error, so
                    // relative gradient directions are preserved. Weight-decay below adds the L2
                    // term after clipping (it is a prior, not a spike guard). Only matrix deltas
                    // participate; vector deltas (e.g. LayerNorm gain/bias) are left unclipped.
                    float normSq = 0f;
                    foreach (var entry in _nodeError)
                        if (entry.Error is IMatrix<float> matrix)
                            for (uint i = 0; i < matrix.RowCount; i++)
                                for (uint j = 0; j < matrix.ColumnCount; j++)
                                    normSq += matrix[i, j] * matrix[i, j];
                    var norm = MathF.Sqrt(normSq);
                    if (norm > GradientClipNorm) {
                        var scale = GradientClipNorm / norm;
                        foreach (var entry in _nodeError)
                            if (entry.Error is IMatrix<float> matrix)
                                matrix.MapInPlace(v => v * scale);
                    }
                }
                if (WeightDecay > 0f) {
                    // Coupled L2 (see the sign note on the update below). Only FeedForward exposes
                    // its parameter matrix through a public interface (IFeedForward); other nodes'
                    // weights are intentionally not decayed here rather than reached for by
                    // reflection. This covers the dominant parameter count (embeddings, FFNs).
                    foreach (var group in _nodeError.GroupBy(d => (d.Node, d.ErrorType))) {
                        if (group.Key.ErrorType != NodeErrorType.Weight || group.Key.Node is not IFeedForward ff)
                            continue;
                        var weight = ff.Weight;
                        foreach (var entry in group) {
                            var error = (IMatrix<float>)entry.Error;
                            if (error.RowCount != weight.RowCount || error.ColumnCount != weight.ColumnCount)
                                continue;
                            // Coupled L2, with the sign this engine needs: the error signal is
                            // target - output and updates ADD it (ascent on the signal, cf.
                            // StochasticGradientDescent.Update). In descent terms the gradient is
                            // -signal, and L2 adds +λ·W to the gradient, so the signal must receive
                            // -λ·W — otherwise "decay" inflates the weights by (1 + λ) per update
                            // and training diverges.
                            for (uint i = 0; i < error.RowCount; i++)
                                for (uint j = 0; j < error.ColumnCount; j++)
                                    error[i, j] -= WeightDecay * weight[i, j];
                        }
                    }
                }
                foreach(var group in _nodeError.GroupBy(d => (d.Node, d.ErrorType))) {
                    if(group.Count() > 1) {
                        // average WITHOUT disposing the individual inputs. In a
                        // recurrent/BPTT graph those error tensors are shared (referenced by multiple
                        // deferred backpropagations / execution history), so disposing them here causes
                        // a use-after-free. Only the computed average is owned by us and is disposed via
                        // `using` below.
                        using var averageError = group.Select(d => d.Error).Average(false);
                        group.Key.Node.ApplyError(group.Key.ErrorType, averageError, this);
                    }else {
                        using var error = group.Single().Error;
                        group.Key.Node.ApplyError(group.Key.ErrorType, error, this);
                    }
                }
            } finally {
                // always clear so a failure (or cancellation) cannot leave stale errors that contaminate
                // the next mini-batch
                _nodeError.Clear();
            }
        }

        public void StartEpoch()
        {
            BeforeEpochStarts?.Invoke(this);
            if (_learningRateSchedule.TryGetValue(++CurrentEpoch, out var newLearningRate)) {
                LearningRate = newLearningRate;
                GraphFactory.Context.UserNotifications?.OnMessage($"Learning rate changed to {newLearningRate}");
            }

            RowCount = 0;
            _timer.Restart();
            _nodeError.Clear();
        }

        public void EndEpoch()
        {
            AfterEpochEnds?.Invoke(this);
            _timer.Stop();
            RowCount = 0;
        }

        public void SetRowCount(uint rowCount)
        {
            RowCount = rowCount;
        }

        public void DeferBackpropagation(IGraphData? errorSignal, Func<IGraphData?, IGraphData?> update)
        {
            _deferredBackpropagation.Push((errorSignal, update));
        }

        public IGraphData? BackpropagateThroughTime(IGraphData? signalOverride, int maxDepth = Int32.MaxValue)
        {
            int depth = 0;
            IGraphData? lastError = null;
            while (_deferredBackpropagation.Count > 0 && depth < maxDepth) {
                var (data, callback) = _deferredBackpropagation.Pop();
                var error = callback(signalOverride ?? data ?? lastError);
                if (error?.HasValue == true)
                    lastError = error;
                ++depth;
            }
            // when maxDepth truncates the walk, any deferred entries still on the stack are
            // discarded. This is now intentional (bounded backpropagation through time)
            _deferredBackpropagation.Clear();
            return lastError;
        }

        public void ScheduleLearningRate(uint atEpoch, float newLearningRate)
        {
            _learningRateSchedule[atEpoch] = newLearningRate;
        }

        public void EnableNodeUpdates(NodeBase node, bool enableUpdates)
        {
            if (enableUpdates)
                _updatesDisabled.Remove(node);
            else
                _updatesDisabled.Add(node);
        }

        public event Action<ILearningContext>? BeforeEpochStarts;
        public event Action<ILearningContext>? AfterEpochEnds;
    }
}
