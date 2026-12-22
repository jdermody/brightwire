using System;
using System.Collections.Generic;
using BrightData.LinearAlgebra;
using BrightWire.ExecutionGraph.Engine.Helper;
using BrightWire.ExecutionGraph.Helper;
using BrightWire.ExecutionGraph.Node;
using BrightWire.Models;

namespace BrightWire.UnitTests.Helper
{
    internal class TestingContext : IGraphContext
    {
        public List<(ExecutionHistory, IBackpropagate)> Forward { get; } = [];
        readonly Dictionary<string, List<(string Name, IGraphData Data)>> _namedData = [];

#pragma warning disable 8618
        public TestingContext(LinearAlgebraProvider<float> lap)
#pragma warning restore 8618
        {
            LearningContext = new MockLearningContext();
            ExecutionContext = new(new MockGraphEngine(lap));
        }

        public void Dispose()
        {
            // nop
        }

        public NodeBase Source { get; }
        public IGraphData Data { get; set; }
        public GraphExecutionContext ExecutionContext { get; }
        public ILearningContext LearningContext { get; }

        public MiniBatch.Sequence BatchSequence { get; }


        public void AddForwardHistory(NodeBase source, IGraphData data, Func<IBackpropagate>? callback, params NodeBase[] prev)
        {
            Forward.Add((new ExecutionHistory(source, data), callback!()));
        }

        public IGraphData Backpropagate(IGraphData? delta)
        {
            throw new NotImplementedException();
        }

        public IGraphData ErrorSignal { get; }

        public void SetOutput(IGraphData data, int channel = 0)
        {
            throw new NotImplementedException();
        }

        public IGraphData GetOutput(int channel = 0)
        {
            throw new NotImplementedException();
        }

        public IGraphData[] Output { get; set; }

        public IEnumerable<ExecutionResult> Results { get; }
        public void ClearForBackpropagation()
        {
            throw new NotImplementedException();
        }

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
    }
}
