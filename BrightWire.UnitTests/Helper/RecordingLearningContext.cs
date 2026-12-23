using System;
using System.Collections.Generic;
using System.Linq;
using BrightData;
using BrightWire.ExecutionGraph;
using BrightWire.ExecutionGraph.Node;

namespace BrightWire.UnitTests.Helper
{
    /// <summary>
    /// A learning context that records every <see cref="ILearningContext.AddError"/> call so tests can
    /// assert the exact bias/weight deltas a node produced. Unlike <see cref="MockLearningContext"/>,
    /// the captured tensors are copied (so the caller may dispose or reuse the originals without
    /// corrupting the record) and <see cref="ApplyUpdates"/> is a no-op that merely records that it ran.
    /// This is the context used to verify the MATH fixes (e.g. tied/conv bias normalisation).
    /// </summary>
    internal sealed class RecordingLearningContext : ILearningContext
    {
        /// <summary>
        /// A single captured error: the type, the originating node and a copy of the tensor.
        /// </summary>
        public readonly record struct RecordedError(NodeErrorType Type, NodeBase Node, ITensor<float> Error);

        /// <summary>
        /// Every error that has been recorded, in the order it was added.
        /// </summary>
        public List<RecordedError> Errors { get; } = [];

        /// <summary>
        /// Number of times <see cref="ApplyUpdates"/> has been invoked.
        /// </summary>
        public int ApplyUpdatesCount { get; private set; }

        public double EpochSeconds { get; set; }
        public long EpochMilliseconds { get; set; }
        public uint CurrentEpoch { get; set; }
        public float LearningRate { get; set; }
        public uint BatchSize { get; set; }
        public float GradientClipNorm { get; set; }
        public float WeightDecay { get; set; }
        public uint RowCount { get; set; }

        public IErrorMetric ErrorMetric { get; set; } = null!;
        public GraphFactory GraphFactory { get; set; } = null!;

#pragma warning disable CS0067 // The event is never used
        public event Action<ILearningContext>? BeforeEpochStarts;
        public event Action<ILearningContext>? AfterEpochEnds;
#pragma warning restore CS0067

        public void AddError(NodeErrorType errorType, NodeBase fromNode, ITensor<float> error)
            => Errors.Add(new RecordedError(errorType, fromNode, error.Clone()));

        public void ApplyUpdates() => ApplyUpdatesCount++;

        public void StartEpoch() { }

        public void EndEpoch() { }

        public void SetRowCount(uint rowCount) => RowCount = rowCount;

        public void DeferBackpropagation(IGraphData? errorSignal, Func<IGraphData?, IGraphData?> update) { }

        public IGraphData? BackpropagateThroughTime(IGraphData? signal, int maxDepth = int.MaxValue) => signal;

        public void ScheduleLearningRate(uint atEpoch, float newLearningRate) { }

        public void EnableNodeUpdates(NodeBase node, bool enableUpdates) { }

        public void ResetEpoch() { }

        /// <summary>
        /// Returns every recorded error produced by <paramref name="node"/> of the given <paramref name="type"/>.
        /// </summary>
        public IEnumerable<RecordedError> ErrorsFor(NodeBase node, NodeErrorType type)
            => Errors.Where(e => ReferenceEquals(e.Node, node) && e.Type == type);

        /// <summary>
        /// Returns the most recently recorded error produced by <paramref name="node"/> of the given
        /// <paramref name="type"/> (or null if none).
        /// </summary>
        public ITensor<float>? LastError(NodeBase node, NodeErrorType type)
            => Errors.LastOrDefault(e => ReferenceEquals(e.Node, node) && e.Type == type).Error;
    }
}