using System;
using System.IO;
using BrightData;

namespace BrightWire.ExecutionGraph.Node.Operation
{
    /// <summary>
    /// Reduces a stacked block-mode signal to one row per sample: for every contiguous block of
    /// <see cref="_blockSize"/> rows, only the <em>last</em> row survives (the other rows are dropped).
    /// This is the graph-side half of the many-to-one mode — the signal reaching the unembedding is
    /// <c>(samples x blockSize x d_model)</c> flattened, and the loss must see only the final position
    /// of each sample, whose logits predict the sample's single label. The data side emits one target
    /// row per sample to match.
    /// <para>
    /// The backpropagation is the exact adjoint: the error signal (one row per sample) is scattered
    /// back into a zero matrix of the input shape, landing only on the last row of each block; every
    /// dropped row receives exactly zero gradient, so no gradient flows into positions the loss never
    /// sees. No parameters are owned, so serialisation persists only the block size.
    /// </para>
    /// </summary>
    internal class LastRow(uint blockSize, string? name = null) : NodeBase(name)
    {
        uint _blockSize = blockSize;

        class Backpropagation(LastRow source, uint blockSize, uint rowCount, uint columnCount)
            : SingleBackpropagationBase<LastRow>(source)
        {
            protected override IGraphData Backpropagate(IGraphData errorSignal, IGraphContext context)
            {
                var es = errorSignal.GetMatrix();
                if (es.RowCount * blockSize != rowCount)
                    throw new InvalidOperationException(
                        $"LastRow backpropagation expected {rowCount} input rows for {es.RowCount} error rows with blockSize {blockSize}");
                var output = context.GetLinearAlgebraProvider()
                    .CreateMatrix(rowCount, columnCount, (_, _) => 0f);
                for (uint s = 0; s < es.RowCount; s++)
                {
                    var targetRow = s * blockSize + blockSize - 1;
                    for (uint j = 0; j < columnCount; j++)
                        output[targetRow, j] = es[s, j];
                }
                return errorSignal.ReplaceWith(output);
            }
        }

        public override (NodeBase FromNode, IGraphData Output, Func<IBackpropagate>? BackProp)
            ForwardSingleStep(IGraphData signal, uint channel, IGraphContext context, NodeBase? source)
        {
            var input = signal.GetMatrix();
            if (_blockSize == 0 || input.RowCount % _blockSize != 0)
                throw new ArgumentException(
                    $"LastRow requires the input row count ({input.RowCount}) to be a multiple of blockSize ({_blockSize})");

            var sampleCount = input.RowCount / _blockSize;
            var output = context.GetLinearAlgebraProvider()
                .CreateMatrix(sampleCount, input.ColumnCount, (i, j) => input[i * _blockSize + _blockSize - 1, j]);
            return (this, signal.ReplaceWith(output), () => new Backpropagation(this, _blockSize, input.RowCount, input.ColumnCount));
        }

        protected override (string Description, byte[] Data) GetInfo()
            => ("LAST", WriteData(WriteTo));

        public override void WriteTo(BinaryWriter writer)
        {
            writer.Write(_blockSize);
        }

        public override void ReadFrom(GraphFactory factory, BinaryReader reader)
        {
            _blockSize = reader.ReadUInt32();
        }
    }
}
