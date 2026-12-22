using System;
using System.IO;
using System.Linq;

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
    /// consumed. The stashed clone is owned by the capture node's backprop (which disposes it); the forward
    /// stash is owned by the context data list. See <see cref="ResidualCapture"/> for the slot-uniqueness
    /// requirement.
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
            // LastOrDefault (not FirstOrDefault): in block mode there is exactly one forward stash per
            // slot per sequence, so this is equivalent, but if the sequential multi-step fallback ever
            // accumulates several entries under one slot we want the *current* position's stash, not the
            // oldest. (The paired capture's error stash uses the same convention.)
            var stashed = context.GetData(ResidualCapture.ForwardType(_slot))
                .Where(d => d.Data.HasValue)
                .Select(d => d.Data)
                .LastOrDefault();
            if (stashed is null)
                throw new InvalidOperationException($"No residual forward stash found for slot '{_slot}' - a ResidualCapture must precede this node in the graph");

            var input = signal.GetMatrix();
            var output = input.Clone();
            var forward = stashed.GetMatrix();
            output.AddInPlace(forward);
            // The forward stash was a clone owned by the context and is consumed exactly once per
            // sequence (block mode); release it promptly rather than holding it until the whole
            // sequence context is disposed - mirroring the paired capture's consume-and-dispose of the
            // error stash. (The now-stale (Name, Data) entry lingers but is never re-read in block mode.)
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
