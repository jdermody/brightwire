using System;
using System.IO;
using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.ExecutionGraph.Node.Layer
{
    /// <summary>
    /// Parameter-free sinusoidal positional embedding (the original Transformer, "Attention Is All
    /// You Need"): <c>PE(pos, 2i) = sin(pos / 10000^(2i/d))</c>, <c>PE(pos, 2i+1) = cos(...)</c>,
    /// added element-wise to the signal. Unlike the learned <see cref="PositionalEmbedding"/>
    /// there are no trainable parameters, so the backprop is the identity and there is nothing to
    /// serialise beyond the dimensions. In block mode positions are <c>0..blockSize-1</c>, tiled
    /// across stacked samples exactly like the learned table.
    /// </summary>
    /// <remarks>
    /// Exists as the A/B counterpart to the learned table: same forward shape, same tiling, zero
    /// parameters. Use it when the sequence length can exceed any learned table or when a
    /// parameter-free baseline is wanted. The frequencies are a pure function of (position, column),
    /// so the table is rebuilt per row count and never cached as a pooled segment.
    /// </remarks>
    internal class SinusoidalPositionalEmbedding : NodeBase
    {
        uint _blockSize, _dModel;

        public SinusoidalPositionalEmbedding(uint blockSize, uint dModel, string? name = null, string? id = null)
            : base(name, id)
        {
            if (blockSize == 0)
                throw new ArgumentOutOfRangeException(nameof(blockSize), "Block size must be at least 1");
            if (dModel == 0)
                throw new ArgumentOutOfRangeException(nameof(dModel), "Model dimension must be at least 1");
            _blockSize = blockSize;
            _dModel = dModel;
        }

        class Backpropagation(SinusoidalPositionalEmbedding source) : SingleBackpropagationBase<SinusoidalPositionalEmbedding>(source)
        {
            protected override IGraphData Backpropagate(IGraphData errorSignal, IGraphContext context)
                => errorSignal; // passthrough: no parameters, input gradient is the identity
        }

        public uint BlockSize => _blockSize;
        public uint DModel => _dModel;

        /// <summary>Sinusoidal value for one (position, column) pair.</summary>
        internal static float Value(uint position, uint column, uint dModel)
        {
            var angle = position / MathF.Pow(10000f, (column / 2f) / dModel);
            return column % 2 == 0 ? MathF.Sin(angle) : MathF.Cos(angle);
        }

        public override (NodeBase FromNode, IGraphData Output, Func<IBackpropagate>? BackProp) ForwardSingleStep(
            IGraphData signal, uint channel, IGraphContext context, NodeBase? source)
        {
            var input = signal.GetMatrix();
            if (input.ColumnCount != _dModel)
                throw new ArgumentException($"SinusoidalPositionalEmbedding expected a {_dModel}-column signal but received {input.ColumnCount} columns", nameof(signal));
            // Clone before adding, matching PositionalEmbedding: never mutate the caller's signal.
            var output = input.Clone();
            for (uint r = 0; r < output.RowCount; r++)
                for (uint j = 0; j < _dModel; j++)
                    output[r, j] += Value((uint)(r % _blockSize), j, _dModel);
            return (this, signal.ReplaceWith(output), () => new Backpropagation(this));
        }

        protected override (string Description, byte[] Data) GetInfo() => ("SINPOS", WriteData(WriteTo));

        public override void WriteTo(BinaryWriter writer)
        {
            writer.Write(_blockSize);
            writer.Write(_dModel);
        }

        public override void ReadFrom(GraphFactory factory, BinaryReader reader)
        {
            _blockSize = reader.ReadUInt32();
            _dModel = reader.ReadUInt32();
        }
    }
}
