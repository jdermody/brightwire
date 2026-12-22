using System;
using System.IO;
using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.ExecutionGraph.Node.Attention
{
    /// <summary>
    /// Multi-head causal self-attention layer (GPT/Transformer-style)
    /// https://arxiv.org/abs/1706.03762
    ///
    /// The model dimension is split into <c>numHeads</c> independent heads of <c>headDim = dModel / numHeads</c>
    /// columns each. Projections follow the FeedForward convention: Wq/Wk/Wv/Wo are (dModel x dModel) matrices
    /// applied as input.Multiply(weight); head h reads columns [h * headDim, (h + 1) * headDim) of the
    /// projected Q/K/V matrices.
    ///
    /// Forward:
    ///   Q = X * Wq, K = X * Wk, V = X * Wv
    ///   per head: scores = (Q_h * K_h^T) / sqrt(headDim), optionally causally masked,
    ///             weights = softmax(scores), attention_h = weights * V_h
    ///   output = Concat(head attentions) * Wo
    /// </summary>
    /// <remarks>
    /// When <c>causal</c> is true (the default, appropriate for decoder-only next-token training), position i
    /// only attends to positions j &lt;= i. Masked positions receive zero softmax weight and therefore exactly
    /// zero gradient through <see cref="AttentionMath.BackwardHead"/>, so no mask special-casing is needed
    /// in the backward pass.
    /// </remarks>
    internal class MultiHeadSelfAttention : NodeBase
    {
        // Not readonly: deserialization bypasses the constructor (GenericActivator.CreateUninitialized)
        // and ReadFrom must assign these fields.
        LinearAlgebraProvider<float> _lap;
        uint _dModel, _numHeads, _headDim;
        bool _causal;
        uint _blockSize;
        IMatrix<float> _Wq, _Wk, _Wv, _Wo;
        IGradientDescentOptimisation _updaterQ, _updaterK, _updaterV, _updaterO;

        /// <summary>
        /// Backpropagation for multi-head self-attention. Head gradients are computed independently through
        /// <see cref="AttentionMath.BackwardHead"/> and recombined into full dModel-wide gradients.
        /// </summary>
        class Backpropagation : SingleBackpropagationBase<MultiHeadSelfAttention>
        {
            readonly IMatrix<float> _input;
            readonly IMatrix<float>[] _headQ, _headK, _headV, _headWeights;
            readonly IMatrix<float> _concat;
            readonly float _scale;

            public Backpropagation(
                MultiHeadSelfAttention source,
                IMatrix<float> input,
                IMatrix<float>[] headQ,
                IMatrix<float>[] headK,
                IMatrix<float>[] headV,
                IMatrix<float>[] headWeights,
                IMatrix<float> concat,
                float scale)
                : base(source)
            {
                _input = input;
                _headQ = headQ;
                _headK = headK;
                _headV = headV;
                _headWeights = headWeights;
                _concat = concat;
                _scale = scale;
            }

            protected override void DisposeMemory(bool isDisposing)
            {
                if (isDisposing) {
                    _headQ?.DisposeAll();
                    _headK?.DisposeAll();
                    _headV?.DisposeAll();
                    _headWeights?.DisposeAll();
                    _concat?.Dispose();
                }
            }

            protected override IGraphData Backpropagate(IGraphData errorSignal, IGraphContext context)
            {
                var source = _source;
                var learningContext = context.LearningContext!;

                // Do not wrap d_output in 'using' as it may be owned by the errorSignal graph data
                var d_output = errorSignal.GetMatrix();

                // d_Wo = concat^T * d_output ; d_concat = d_output * Wo^T
                using var d_Wo = _concat.TransposeThisAndMultiply(d_output);
                learningContext.AddError(NodeErrorType.SelfAttentionO, source, d_Wo.Clone());
                using var d_concat = d_output.TransposeAndMultiply(source._Wo);

                // Per-head gradients, then recombined into dModel-wide d_Q/d_K/d_V
                var headDim = source._headDim;
                var dQParts = new IMatrix<float>[_headQ.Length];
                var dKParts = new IMatrix<float>[_headK.Length];
                var dVParts = new IMatrix<float>[_headV.Length];
                for (var h = 0; h < _headQ.Length; h++) {
                    using var d_attention = AttentionMath.SliceColumns(source._lap, d_concat, (uint)(h * headDim), headDim);
                    var (dQ, dK, dV) = AttentionMath.BackwardHead(
                        d_attention, _headWeights[h], _headQ[h], _headK[h], _headV[h], _scale);
                    dQParts[h] = dQ;
                    dKParts[h] = dK;
                    dVParts[h] = dV;
                }

                using var d_Q = AttentionMath.ConcatColumns(dQParts);
                using var d_K = AttentionMath.ConcatColumns(dKParts);
                using var d_V = AttentionMath.ConcatColumns(dVParts);

                // Weight gradients fold in the input: d_W? = input^T * d_? (activation gradients alone are
                // NOT weight gradients - see the note on SelfAttention.Backpropagation)
                using var d_Wq = _input.TransposeThisAndMultiply(d_Q);
                using var d_Wk = _input.TransposeThisAndMultiply(d_K);
                using var d_Wv = _input.TransposeThisAndMultiply(d_V);
                learningContext.AddError(NodeErrorType.SelfAttentionQ, source, d_Wq.Clone());
                learningContext.AddError(NodeErrorType.SelfAttentionK, source, d_Wk.Clone());
                learningContext.AddError(NodeErrorType.SelfAttentionV, source, d_Wv.Clone());

                // Upstream error: d_input = d_Q * Wq^T + d_K * Wk^T + d_V * Wv^T
                using var d_input_Q = d_Q.TransposeAndMultiply(source._Wq);
                using var d_input_K = d_K.TransposeAndMultiply(source._Wk);
                using var d_input_V = d_V.TransposeAndMultiply(source._Wv);

                var d_input = d_input_Q.Clone();
                d_input.AddInPlace(d_input_K);
                d_input.AddInPlace(d_input_V);

                return errorSignal.ReplaceWith(d_input);
            }
        }

        public MultiHeadSelfAttention(
            LinearAlgebraProvider<float> lap,
            uint dModel,
            uint numHeads,
            IWeightInitialisation weightInit,
            Func<IMatrix<float>, IGradientDescentOptimisation> updater,
            bool causal = true,
            uint blockSize = 0,
            string? name = null,
            string? id = null)
            : base(name, id)
        {
            if (dModel == 0)
                throw new ArgumentOutOfRangeException(nameof(dModel), "Model dimension must be at least 1");
            if (numHeads == 0)
                throw new ArgumentOutOfRangeException(nameof(numHeads), "Number of heads must be at least 1");
            if (numHeads > dModel)
                throw new ArgumentException($"Number of heads {numHeads} must not exceed the model dimension {dModel} (head dimension would be 0)", nameof(numHeads));
            if (dModel % numHeads != 0)
                throw new ArgumentException($"Model dimension {dModel} must be divisible by the number of heads {numHeads}", nameof(dModel));

            _lap = lap;
            _dModel = dModel;
            _numHeads = numHeads;
            _headDim = dModel / numHeads;
            _causal = causal;
            _blockSize = blockSize;

            // Projections are (dModel x dModel), applied as input.Multiply(weight)
            _Wq = weightInit.CreateWeight(dModel, dModel);
            _Wk = weightInit.CreateWeight(dModel, dModel);
            _Wv = weightInit.CreateWeight(dModel, dModel);
            _Wo = weightInit.CreateWeight(dModel, dModel);

            _updaterQ = updater(_Wq);
            _updaterK = updater(_Wk);
            _updaterV = updater(_Wv);
            _updaterO = updater(_Wo);
        }

        public uint DModel => _dModel;
        public uint NumHeads => _numHeads;
        public uint HeadDim => _headDim;
        public bool IsCausal => _causal;
        public uint BlockSize => _blockSize;

        public override (NodeBase FromNode, IGraphData Output, Func<IBackpropagate>? BackProp) ForwardSingleStep(
            IGraphData signal, uint channel, IGraphContext context, NodeBase? source)
        {
            var input = signal.GetMatrix();
            var scale = 1f / (float)Math.Sqrt(_headDim);

            // Project to Q, K, V (each seq x dModel), then slice per head. The slices are copies owned by
            // the Backpropagation object; the full projections are disposed here.
            using var Q = input.Multiply(_Wq);
            using var K = input.Multiply(_Wk);
            using var V = input.Multiply(_Wv);

            var headQ = new IMatrix<float>[_numHeads];
            var headK = new IMatrix<float>[_numHeads];
            var headV = new IMatrix<float>[_numHeads];
            var headWeights = new IMatrix<float>[_numHeads];
            var headAttention = new IMatrix<float>[_numHeads];
            for (var h = 0; h < _numHeads; h++) {
                var start = (uint)(h * _headDim);
                headQ[h] = AttentionMath.SliceColumns(_lap, Q, start, _headDim);
                headK[h] = AttentionMath.SliceColumns(_lap, K, start, _headDim);
                headV[h] = AttentionMath.SliceColumns(_lap, V, start, _headDim);
                var (weights, attention) = AttentionMath.ForwardHead(_lap, headQ[h], headK[h], headV[h], scale, _causal, _blockSize);
                headWeights[h] = weights;
                headAttention[h] = attention;
            }

            // concat consumes headAttention; output = concat * Wo
            var concat = AttentionMath.ConcatColumns(headAttention);
            var output = concat.Multiply(_Wo);

            return (this, signal.ReplaceWith(output), () => new Backpropagation(
                this,
                input,
                headQ,
                headK,
                headV,
                headWeights,
                concat,
                scale)
            );
        }

        public override void ApplyError(NodeErrorType type, ITensor<float> delta, ILearningContext context)
        {
            var d = (IMatrix<float>)delta;
            switch (type) {
                case NodeErrorType.SelfAttentionQ:
                    _updaterQ.Update(_Wq, d, context);
                    break;
                case NodeErrorType.SelfAttentionK:
                    _updaterK.Update(_Wk, d, context);
                    break;
                case NodeErrorType.SelfAttentionV:
                    _updaterV.Update(_Wv, d, context);
                    break;
                case NodeErrorType.SelfAttentionO:
                    _updaterO.Update(_Wo, d, context);
                    break;
                default:
                    throw new NotImplementedException($"Unknown error type {type}");
            }
        }

        protected override void DisposeInternal(bool isDisposing)
        {
            if (isDisposing) {
                _Wq?.Dispose();
                _Wk?.Dispose();
                _Wv?.Dispose();
                _Wo?.Dispose();
                _updaterQ?.Dispose();
                _updaterK?.Dispose();
                _updaterV?.Dispose();
                _updaterO?.Dispose();
            }
        }

        protected override (string Description, byte[] Data) GetInfo()
        {
            return ("MHSA", WriteData(WriteTo));
        }

        public override void WriteTo(BinaryWriter writer)
        {
            writer.Write(_dModel);
            writer.Write(_numHeads);
            writer.Write(_causal);
            writer.Write(_blockSize);
            _Wq.WriteTo(writer);
            _Wk.WriteTo(writer);
            _Wv.WriteTo(writer);
            _Wo.WriteTo(writer);
        }

        public override void ReadFrom(GraphFactory factory, BinaryReader reader)
        {
            _lap = factory.LinearAlgebraProvider;
            var dModel = reader.ReadUInt32();
            var numHeads = reader.ReadUInt32();
            var causal = reader.ReadBoolean();
            if (dModel == 0 || numHeads == 0 || numHeads > dModel || dModel % numHeads != 0)
                throw new ArgumentException($"Stored model dimension {dModel} is not divisible by the number of heads {numHeads}");

            _dModel = dModel;
            _numHeads = numHeads;
            _headDim = dModel / numHeads;
            _causal = causal;
            _blockSize = reader.ReadUInt32();

            var wq = factory.Context.ReadMatrixFrom(reader);
            var wk = factory.Context.ReadMatrixFrom(reader);
            var wv = factory.Context.ReadMatrixFrom(reader);
            var wo = factory.Context.ReadMatrixFrom(reader);

            if (_Wq == null) _Wq = wq.Create(_lap); else wq.CopyTo(_Wq);
            if (_Wk == null) _Wk = wk.Create(_lap); else wk.CopyTo(_Wk);
            if (_Wv == null) _Wv = wv.Create(_lap); else wv.CopyTo(_Wv);
            if (_Wo == null) _Wo = wo.Create(_lap); else wo.CopyTo(_Wo);

            _updaterQ ??= factory.CreateWeightUpdater(_Wq);
            _updaterK ??= factory.CreateWeightUpdater(_Wk);
            _updaterV ??= factory.CreateWeightUpdater(_Wv);
            _updaterO ??= factory.CreateWeightUpdater(_Wo);
        }
    }
}