using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml;
using BrightData;
using BrightData.Helper;
using BrightData.LinearAlgebra;
using BrightWire.ExecutionGraph.Helper;
using BrightWire.ExecutionGraph.Node;
using BrightWire.Models;

namespace BrightWire.ExecutionGraph.Engine.Helper
{
    class TrainingGraphSequenceContext : SequenceContextBase, IGraphContext
    {
        readonly List<ExecutionHistory> _forward = [];
        readonly Dictionary<NodeBase, ExecutionNode> _nodeExecution = [];

        public TrainingGraphSequenceContext(
            ILearningContext? learningContext, 
            GraphExecutionContext executionContext,
            MiniBatch.Sequence batchSequence) : base(batchSequence)
        {
            LearningContext = learningContext;
            ExecutionContext = executionContext;
            BatchSequence.GraphContext = this;
        }

        bool _disposed;
        public void Dispose()
        {
            // Idempotent: a context may legitimately be yielded more than once (e.g. before
            // and after a continuation), and disposing its IBackpropagate resources twice
            // is not safe for all implementations.
            if (_disposed) return;
            _disposed = true;
            // backpropagation has completed by the time the context is disposed, so release the
            // per-step IBackpropagate resources (e.g. SimpleAttention's cached softmax) to avoid a leak
            foreach (var item in _forward)
                item.Backpropagation?.Dispose();
            DisposeNamedData(isDisposing: true);
        }

        public GraphExecutionContext ExecutionContext { get; }
        public ILearningContext? LearningContext { get; }
        public LinearAlgebraProvider<float> LinearAlgebraProvider => ExecutionContext.LinearAlgebraProvider;

        public void AddForwardHistory(NodeBase source, IGraphData data, Func<IBackpropagate>? callback, params NodeBase[] prev)
        {
            var action = new ExecutionHistory(source, data);
            if (callback != null && LearningContext != null)
                action.Backpropagation = callback();
            _forward.Add(action);

            // add the history to the execution node
            if (!_nodeExecution.TryGetValue(source, out var executionNode))
                _nodeExecution.Add(source, executionNode = new ExecutionNode());
            executionNode.Add(action);

            // connect the node to its parents in the graph
            foreach(var item in prev)
                _nodeExecution[item].AddDescendant(executionNode);
        }

        public string AsXml
        {
            get
            {
                var sb = new StringBuilder();
                using (var writer = XmlWriter.Create(sb)) {
                    writer.WriteStartElement("context");
                    var first = _forward.FirstOrDefault();
                    if (first != null) {
                        _nodeExecution[first.Source].WriteTo(writer);
                    }

                    writer.WriteEndElement();
                }

                return sb.ToString();
            }
        }

        public ExecutionNode GetExecutionNode(NodeBase node) => _nodeExecution[node];

        public IGraphData? Backpropagate(IGraphData? delta)
        {
            var source = _forward.LastOrDefault()?.Source;
            var curr = _nodeExecution[source ?? throw new ArgumentException("No target node")];
            foreach (var item in curr.Backpropagate(this, delta, curr)) {
                if (item.HasValue) {
#if DEBUG
                    // compare shape + values: IMatrix has no != overload, so the previous reference
                    // comparison would spuriously throw for two distinct-but-equal matrices (fan-out)
                    if (ErrorSignal?.HasValue == true) {
                        var existing = ErrorSignal.GetMatrix();
                        var incoming = item.GetMatrix();
                        if (existing.RowCount != incoming.RowCount || existing.ColumnCount != incoming.ColumnCount
                            || !Math<float>.AreApproximatelyEqual(existing, incoming))
                            throw new InvalidOperationException("Unexpected");
                    }
#endif
                    ErrorSignal = item;
                }
            }
            return ErrorSignal;
        }

        public IGraphData? ErrorSignal { get; private set; } = null;
        public IEnumerable<ExecutionResult> Results
        {
            get
            {
                if (Data.HasValue) {
                    var ret = new ExecutionResult(BatchSequence, Data.GetMatrix(), ExecutionContext.WantInputInExecutionResults);
                    if (ErrorSignal != null)
                        ret.Error = ErrorSignal.GetMatrix().AllRowsAsReadOnly(true);
                    yield return ret;
                }
            }
        }

        public void ClearForBackpropagation()
        {
            foreach (var item in _nodeExecution)
                item.Value.ClearForBackpropagation();
        }

        public string Trace()
        {
            var target = BatchSequence.Target;
            var output = Data;
            var error = ErrorSignal;
            var ret = new StringBuilder();

            if (target?.HasValue == true && output.HasValue && error?.HasValue == true) {
                var t = target.GetMatrix().Segment;
                var o = output.GetMatrix().Segment;
                var e = error.GetMatrix().Segment;
                if (t.Size == o.Size && o.Size == e.Size) {
                    for (uint i = 0, len = t.Size; i < len; i++) {
                        ret.AppendLine($"{i}) output: {o[i]}, target: {t[i]}, error: {e[i]}");
                    }
                }
            }

            return ret.ToString();
        }
    }
}
