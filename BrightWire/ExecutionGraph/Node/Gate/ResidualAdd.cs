using System;
using System.IO;

namespace BrightWire.ExecutionGraph.Node.Gate
{
    /// <summary>
    /// Second half of the residual (skip) connection pair. Retrieves the signal stashed by the paired
    /// <see cref="ResidualCapture"/> node and outputs <c>signal + stashed</c> (never mutating the stashed
    /// copy). During backpropagation it stashes a clone of the incoming (raw output) error under the slot
    /// for the capture node to consume, then passes the error on unchanged as the f-branch contribution.
    /// </summary>
    /// <remarks>
    /// Backpropagation order is enforced by graph topology: the add node sits downstream of the capture
    /// node, so its backprop always runs before the capture node's - the stash is populated before it is
    /// consumed. Both stashes are consumed exactly once via <see cref="IGraphContext.TakeData"/> (which
    /// removes the entry from the context) and then disposed by the consumer. See
    /// <see cref="ResidualCapture"/> for the slot-uniqueness requirement.
    /// </remarks>
    internal class ResidualAdd(string slot, string? name = null) : NodeBase(name)
    {
        string _slot = slot;

        class Backpropagation(ResidualAdd source) : SingleBackpropagationBase<ResidualAdd>(source)
        {
            protected override IGraphData Backpropagate(IGraphData errorSignal, IGraphContext context)
            {
                // stash a clone of the raw output error for the paired capture node to consume, then
                // pass the error on unchanged (the f-branch contribution)
                var stashed = errorSignal.GetMatrix().Clone();
                context.SetData(_source.Id, ResidualCapture.ErrorType(_source._slot), stashed.AsGraphData());
                return errorSignal;
            }
        }

        public string Slot => _slot;

        public override (NodeBase FromNode, IGraphData Output, Func<IBackpropagate>? BackProp) ForwardSingleStep(IGraphData signal, uint channel, IGraphContext context, NodeBase? source)
        {
            // TakeData removes the most recent entry for the slot, so the stash is consumed exactly
            // once (a later execution of the same slot in this sequence finds a fresh stash or throws,
            // rather than re-reading a disposed one) and nothing is left behind in the context.
            var entry = context.TakeData(ResidualCapture.ForwardType(_slot));
            if (entry is null || !entry.Value.Data.HasValue)
                throw new InvalidOperationException($"No residual forward stash found for slot '{_slot}' - a ResidualCapture must precede this node in the graph");

            var input = signal.GetMatrix();
            var output = input.Clone();
            var forward = entry.Value.Data.GetMatrix();
            output.AddInPlace(forward);
            forward.Dispose();
            return (this, signal.ReplaceWith(output), () => new Backpropagation(this));
        }

        protected override (string Description, byte[] Data) GetInfo()
        {
            return ("RADD", WriteData(WriteTo));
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
