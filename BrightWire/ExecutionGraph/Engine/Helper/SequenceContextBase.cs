using System.Collections.Generic;
using System.Linq;
using BrightWire.ExecutionGraph.Helper;

namespace BrightWire.ExecutionGraph.Engine.Helper
{
    class SequenceContextBase(MiniBatch.Sequence batchSequence)
    {
        readonly Dictionary<string, List<(string Name, IGraphData Data)>> _namedData = [];
        readonly Dictionary<int, IGraphData> _output = [];

        public IGraphData Data { get; set; } = GraphData.Null;
        public MiniBatch.Sequence BatchSequence { get; } = batchSequence;

        public void SetOutput(IGraphData data, int channel = 0)
        {
            _output[channel] = data;
        }

        public IGraphData? GetOutput(int channel = 0)
        {
            return _output.GetValueOrDefault(channel);
        }

        public IGraphData[] Output => _output
            .OrderBy(kv => kv.Key)
            .Select(kv => kv.Value)
            .ToArray()
        ;

        public void SetData(string name, string type, IGraphData data)
        {
            if (!_namedData.TryGetValue(type, out var list))
                _namedData.Add(type, list = []);
            list.Add((name, data));
        }

        public IEnumerable<(string Name, IGraphData Data)> GetData(string type)
        {
            if (_namedData.TryGetValue(type, out var ret))
                return ret;
            return [];
        }

        public (string Name, IGraphData Data)? TakeData(string type)
        {
            if (!_namedData.TryGetValue(type, out var list) || list.Count == 0)
                return null;
            var last = list[^1];
            list.RemoveAt(list.Count - 1);
            if (list.Count == 0)
                _namedData.Remove(type);
            return last;
        }

        /// <summary>
        /// Drops every stash still held in the named-data table without disposing the
        /// underlying matrices. Stashes are either borrowed references to matrices that
        /// other parts of the run still need (e.g. <see cref="BrightWire.ExecutionGraph.Node.Gate.ReverseTemporalJoin"/>
        /// reads the recurrent output stashed via <c>SetMemory</c> from a later sequence's
        /// continuation, after this context has been yielded and disposed) or clones
        /// owned by the linear-algebra scope. Disposing them here returned pooled arrays
        /// to <c>ArrayPool.Shared</c> while they were still live - harmless when run
        /// serially (the array happened to still hold the old bytes), but under
        /// concurrency another engine reuses the array and silently corrupts the
        /// pending read. Scope pop remains the single owner of tensor lifetime.
        /// </summary>
        protected void DisposeNamedData(bool isDisposing)
        {
            if (!isDisposing)
                return;
            _namedData.Clear();
        }
    }
}
