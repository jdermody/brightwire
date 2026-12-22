using System;
using System.IO;

namespace BrightWire.ExecutionGraph.Node.Gate
{
    /// <summary>
    /// First half of the residual (skip) connection pair. Stashes a clone of the incoming signal in
    /// per-sequence graph-context data under the given slot, then passes the signal through unchanged.
    /// During backpropagation it retrieves the raw output error stashed by the paired
    /// <see cref="ResidualAdd"/> node and adds it to the passing (f-branch) error signal, yielding
    /// <c>dL/dx = dL/dy + f'(x)^T · dL/dy</c> - the correct two-path residual gradient.
    /// </summary>
    /// <remarks>
    /// The slot string is the only persisted state and is used as the context-data key, so slot names must
    /// be unique per block instance (multi-block stacking with a shared slot would corrupt each other's
    /// stashes). Context data is per-sequence, which is exactly the lifetime a residual stash needs. Both
    /// stashes are consumed exactly once via <see cref="IGraphContext.TakeData"/> (which removes the entry
    /// from the context) and disposed by the consumer - the paired add node for the forward stash, this
    /// node's backprop for the error stash.
    /// </remarks>
    internal class ResidualCapture(string slot, string? name = null) : NodeBase(name)
    {
        string _slot = slot;

        /// <summary>
        /// Context-data type key for the forward signal stash
        /// </summary>
        internal static string ForwardType(string slot) => $"residual/{slot}/forward";

        /// <summary>
        /// Context-data type key for the stashed raw output error
        /// </summary>
        internal static string ErrorType(string slot) => $"residual/{slot}/error";

        class Backpropagation(ResidualCapture source) : SingleBackpropagationBase<ResidualCapture>(source)
        {
            protected override IGraphData Backpropagate(IGraphData errorSignal, IGraphContext context)
            {
                var fBranch = errorSignal.GetMatrix();

                // The paired add node (downstream, backpropagated first) stashed the raw output error
                // under the slot. TakeData removes the most recent entry, so the stash is consumed
                // exactly once - a second backprop for the same slot finds nothing rather than
                // re-adding a disposed error. If present, add it to the passing f-branch error to
                // form the full residual input gradient, then dispose the stash.
                var entry = context.TakeData(ResidualCapture.ErrorType(_source._slot));
                if (entry is null)
                    return errorSignal;

                var raw = entry.Value.Data.GetMatrix();
                var combined = fBranch.Clone();
                combined.AddInPlace(raw);
                // the stashed error was a clone owned by this node's backprop - release it once consumed
                raw.Dispose();
                return errorSignal.ReplaceWith(combined);
            }
        }

        public string Slot => _slot;

        public override (NodeBase FromNode, IGraphData Output, Func<IBackpropagate>? BackProp) ForwardSingleStep(IGraphData signal, uint channel, IGraphContext context, NodeBase? source)
        {
            // stash a clone (never the borrowed reference) for the paired add node, then pass through
            var stashed = signal.GetMatrix().Clone();
            context.SetData(Id, ForwardType(_slot), stashed.AsGraphData());
            return (this, signal, () => new Backpropagation(this));
        }

        protected override (string Description, byte[] Data) GetInfo()
        {
            return ("RCAP", WriteData(WriteTo));
        }

        public override void WriteTo(BinaryWriter writer)
        {
            writer.Write(_slot);
        }

        public override void ReadFrom(GraphFactory factory, BinaryReader reader)
        {
            _slot = reader.ReadString();
        }
    }
}
