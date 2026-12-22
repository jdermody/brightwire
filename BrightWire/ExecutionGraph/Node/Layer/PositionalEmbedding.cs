using System;
using System.IO;
using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.ExecutionGraph.Node.Layer
{
    /// <summary>
    /// Learned positional embedding (nanoGPT-style). Owns a <c>(blockSize x dModel)</c> table and adds it
    /// element-wise to the incoming signal: <c>y[i,:] = x[i,:] + table[i,:]</c>.
    /// https://arxiv.org/abs/1706.03762
    /// </summary>
    /// <remarks>
    /// In block mode the sequence length equals <c>blockSize</c>, so positions are fixed <c>0..blockSize-1</c>
    /// and each table row is used exactly once per sample. The forward is an element-wise add (a pure
    /// translation), so the input gradient is the identity (the error passes through unchanged) and the
    /// table gradient is exactly the incoming error: <c>dTable = dY</c> (no scatter needed).
    ///
    /// The table is a learned parameter routed via <see cref="NodeErrorType.Weight"/> with a single
    /// <see cref="IGradientDescentOptimisation"/>. A parameter-free sinusoidal variant is possible but the
    /// learned table is the default (matches nanoGPT and is trivially serialised).
    /// </remarks>
    internal class PositionalEmbedding : NodeBase
    {
        // Not readonly: deserialization bypasses the constructor (GenericActivator.CreateUninitialized)
        // and ReadFrom must assign these fields.
        LinearAlgebraProvider<float> _lap;
        uint _blockSize, _dModel;
        IMatrix<float> _table;
        IGradientDescentOptimisation _updater;

        class Backpropagation(PositionalEmbedding source) : SingleBackpropagationBase<PositionalEmbedding>(source)
        {
            protected override IGraphData Backpropagate(IGraphData errorSignal, IGraphContext context)
            {
                var learningContext = context.LearningContext!;

                // Do not wrap d_output in 'using' as it may be owned by the errorSignal graph data
                var dY = errorSignal.GetMatrix();

                // Reduce the tiled gradient back to the table: table row i contributed to signal rows
                // i, i+blockSize, i+2*blockSize, ... so its gradient is the sum of those rows' errors.
                // For a single block (no tiling) this is exactly dY.
                var dTable = _source._lap.CreateMatrix(_source._blockSize, _source._dModel, (i, j) =>
                {
                    float sum = 0f;
                    for (uint r = i; r < dY.RowCount; r += _source._blockSize)
                        sum += dY[r, j];
                    return sum;
                });
                learningContext.AddError(NodeErrorType.Weight, _source, dTable);

                // input gradient is the identity - pass the error through unchanged
                return errorSignal;
            }
        }

        public PositionalEmbedding(
            LinearAlgebraProvider<float> lap,
            uint blockSize,
            uint dModel,
            IWeightInitialisation weightInit,
            Func<IMatrix<float>, IGradientDescentOptimisation> updater,
            string? name = null,
            string? id = null)
            : base(name, id)
        {
            if (blockSize == 0)
                throw new ArgumentOutOfRangeException(nameof(blockSize), "Block size must be at least 1");
            if (dModel == 0)
                throw new ArgumentOutOfRangeException(nameof(dModel), "Model dimension must be at least 1");

            _lap = lap;
            _blockSize = blockSize;
            _dModel = dModel;
            _table = weightInit.CreateWeight(blockSize, dModel);
            _updater = updater(_table);
        }

        public uint BlockSize => _blockSize;
        public uint DModel => _dModel;
        public IMatrix<float> Table => _table;

        public override (NodeBase FromNode, IGraphData Output, Func<IBackpropagate>? BackProp) ForwardSingleStep(
            IGraphData signal, uint channel, IGraphContext context, NodeBase? source)
        {
            var input = signal.GetMatrix();
            if (input.ColumnCount != _dModel)
                throw new ArgumentException($"PositionalEmbedding expected a {_dModel}-column signal but received {input.ColumnCount} columns", nameof(signal));
            var rows = input.RowCount;

            // Tile the table across stacked samples: a non-sequential mini-batch stacks (samples x block)
            // rows into one signal, and every sample uses the same positional offsets 0..blockSize-1
            // (nanoGPT behavior). For a single block this is exactly the table itself.
            using var tiled = _lap.CreateMatrix(rows, _dModel, (i, j) => _table[i % _blockSize, j]);
            var output = input.Clone();
            output.AddInPlace(tiled);
            return (this, signal.ReplaceWith(output), () => new Backpropagation(this));
        }

        public override void ApplyError(NodeErrorType type, ITensor<float> delta, ILearningContext context)
        {
            switch (type) {
                case NodeErrorType.Weight:
                    _updater.Update(_table, (IMatrix<float>)delta, context);
                    break;
                default:
                    throw new NotImplementedException($"Unknown error type {type}");
            }
        }

        protected override void DisposeInternal(bool isDisposing)
        {
            if (isDisposing) {
                _table?.Dispose();
                _updater?.Dispose();
            }
        }

        protected override (string Description, byte[] Data) GetInfo()
        {
            return ("POSEM", WriteData(WriteTo));
        }

        public override void WriteTo(BinaryWriter writer)
        {
            writer.Write(_blockSize);
            writer.Write(_dModel);
            _table.WriteTo(writer);
        }

        public override void ReadFrom(GraphFactory factory, BinaryReader reader)
        {
            _lap = factory.LinearAlgebraProvider;
            _blockSize = reader.ReadUInt32();
            _dModel = reader.ReadUInt32();

            var table = factory.Context.ReadMatrixFrom(reader);
            if (_table == null)
                _table = table.Create(_lap);
            else {
                if (table.RowCount != _table.RowCount || table.ColumnCount != _table.ColumnCount)
                    throw new ArgumentException($"Loaded table shape {table.RowCount}x{table.ColumnCount} does not match the existing table shape {_table.RowCount}x{_table.ColumnCount}");
                table.CopyTo(_table);
            }

            _updater ??= factory.CreateWeightUpdater(_table);
        }
    }
}
