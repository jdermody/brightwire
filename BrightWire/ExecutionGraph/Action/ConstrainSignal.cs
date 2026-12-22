using System;
using System.Globalization;
using BrightWire.ExecutionGraph.Node;

namespace BrightWire.ExecutionGraph.Action
{
    /// <summary>
    /// Constrains the signal through the graph to lie between two values
    /// </summary>
    internal class ConstrainSignal(float min = -1f, float max = 1f) : IAction
    {
        float _min = min, _max = max;

        public IGraphData Execute(IGraphData input, IGraphContext context, NodeBase node)
        {
            var matrix = input.GetMatrix();
            matrix.ConstrainInPlace(_min, _max);
            return input;
        }

        public void Initialise(string data)
        {
            var pos = data.IndexOf(':');
            if (pos < 0)
                throw new FormatException($"Invalid ConstrainSignal data (expected 'min:max'): '{data}'");
            // use the invariant culture so round-tripping is independent of the machine's decimal separator
            if (!float.TryParse(data[..pos], NumberStyles.Float, CultureInfo.InvariantCulture, out _min))
                throw new FormatException($"Invalid min value in ConstrainSignal data: '{data}'");
            if (!float.TryParse(data[(pos + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out _max))
                throw new FormatException($"Invalid max value in ConstrainSignal data: '{data}'");
        }

        public string Serialise() => $"{_min.ToString(CultureInfo.InvariantCulture)}:{_max.ToString(CultureInfo.InvariantCulture)}";
    }
}
