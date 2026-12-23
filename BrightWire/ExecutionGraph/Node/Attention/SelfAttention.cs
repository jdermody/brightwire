using System;
using System.IO;
using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.ExecutionGraph.Node.Attention
{
    /// <summary>
    /// Single-head scaled dot-product self-attention layer (Transformer-style)
    /// https://arxiv.org/abs/1706.03762
    /// 
    /// Forward:
    ///   Q = X * Wq, K = X * Wk, V = X * Wv
    ///   scores = (Q * K^T) / sqrt(d_k)
    ///   weights = softmax(scores)
    ///   attention = weights * V
    ///   output = attention * Wo
    /// </summary>
    /// <remarks>
    /// Projection matrices follow the FeedForward convention: Wq/Wk/Wv are (inputSize x attentionSize)
    /// and Wo is (attentionSize x outputSize), applied as input.Multiply(weight).
    /// </remarks>
    internal class SelfAttention : NodeBase
    {
        LinearAlgebraProvider<float> _lap;
        IMatrix<float> _Wq, _Wk, _Wv, _Wo;
        IGradientDescentOptimisation _updaterQ, _updaterK, _updaterV, _updaterO;
        uint _inputSize, _attentionSize, _outputSize;

        /// <summary>
        /// Backpropagation for self-attention
        /// </summary>
        class Backpropagation : SingleBackpropagationBase<SelfAttention>
        {
            readonly IMatrix<float> _input;
            readonly IMatrix<float> _Q;
            readonly IMatrix<float> _K;
            readonly IMatrix<float> _V;
            readonly IMatrix<float> _attentionWeights;
            readonly IMatrix<float> _attention;
            readonly float _scale;

            public Backpropagation(
                SelfAttention source,
                IMatrix<float> input,
                IMatrix<float> Q,
                IMatrix<float> K,
                IMatrix<float> V,
                IMatrix<float> attentionWeights,
                IMatrix<float> attention,
                float scale)
                : base(source)
            {
                _input = input;
                _Q = Q;
                _K = K;
                _V = V;
                _attentionWeights = attentionWeights;
                _attention = attention;
                _scale = scale;
            }

            protected override void DisposeMemory(bool isDisposing)
            {
                if (isDisposing) {
                    _Q?.Dispose();
                    _K?.Dispose();
                    _V?.Dispose();
                    _attentionWeights?.Dispose();
                    _attention?.Dispose();
                }
            }

            protected override IGraphData Backpropagate(IGraphData errorSignal, IGraphContext context)
            {
                var learningContext = context.LearningContext!;

                // Do not wrap d_output in 'using' as it may be owned by the errorSignal graph data
                var d_output = errorSignal.GetMatrix();

                // d_attention = d_output * Wo^T ; d_Wo = attention^T * d_output
                using var d_attention = d_output.TransposeAndMultiply(_source._Wo);
                using var d_Wo = _attention.TransposeThisAndMultiply(d_output);
                learningContext.AddError(NodeErrorType.SelfAttentionO, _source, d_Wo.Clone());

                // Per-head softmax/score gradients via the shared attention mathematics. Masked positions
                // (if the node is ever made causal) carry zero weight and therefore zero gradient.
                var (d_Q, d_K, d_V) = AttentionMath.BackwardHead(_source._lap, d_attention, _attentionWeights, _Q, _K, _V, _scale);

                // Weight gradients are w.r.t. the projection matrices, so the input must be folded in:
                // d_Wq = input^T * d_Q (and likewise for K and V). The activation gradients d_Q/d_K/d_V
                // alone are NOT weight gradients - passing them to the updaters corrupts training.
                using var d_Wq = _input.TransposeThisAndMultiply(d_Q);
                using var d_Wk = _input.TransposeThisAndMultiply(d_K);
                using var d_Wv = _input.TransposeThisAndMultiply(d_V);
                learningContext.AddError(NodeErrorType.SelfAttentionQ, _source, d_Wq.Clone());
                learningContext.AddError(NodeErrorType.SelfAttentionK, _source, d_Wk.Clone());
                learningContext.AddError(NodeErrorType.SelfAttentionV, _source, d_Wv.Clone());

                // Upstream error: d_input = d_Q * Wq^T + d_K * Wk^T + d_V * Wv^T
                using var d_input_Q = d_Q.TransposeAndMultiply(_source._Wq);
                using var d_input_K = d_K.TransposeAndMultiply(_source._Wk);
                using var d_input_V = d_V.TransposeAndMultiply(_source._Wv);

                var d_input = d_input_Q.Clone();
                d_input.AddInPlace(d_input_K);
                d_input.AddInPlace(d_input_V);

                d_Q.Dispose();
                d_K.Dispose();
                d_V.Dispose();

                return errorSignal.ReplaceWith(d_input);
            }
        }

        public SelfAttention(
            LinearAlgebraProvider<float> lap,
            uint inputSize,
            uint attentionSize,
            IWeightInitialisation weightInit,
            Func<IMatrix<float>, IGradientDescentOptimisation> updater,
            string? name,
            string? id = null)
            : base(name, id)
        {
            _lap = lap;
            _inputSize = inputSize;
            _attentionSize = attentionSize;
            _outputSize = attentionSize; // output same as attention size

            // Initialize weight matrices using the FeedForward convention: a projection applied as
            // input.Multiply(weight) is stored as (inputSize x outputSize).
            _Wq = weightInit.CreateWeight(inputSize, attentionSize);
            _Wk = weightInit.CreateWeight(inputSize, attentionSize);
            _Wv = weightInit.CreateWeight(inputSize, attentionSize);
            _Wo = weightInit.CreateWeight(attentionSize, _outputSize);

            _updaterQ = updater(_Wq);
            _updaterK = updater(_Wk);
            _updaterV = updater(_Wv);
            _updaterO = updater(_Wo);
        }

        public uint InputSize => _inputSize;
        public uint AttentionSize => _attentionSize;
        public uint OutputSize => _outputSize;

        public override (NodeBase FromNode, IGraphData Output, Func<IBackpropagate>? BackProp) ForwardSingleStep(
            IGraphData signal, uint channel, IGraphContext context, NodeBase? source)
        {
            var input = signal.GetMatrix();
            var scale = 1f / (float)Math.Sqrt(_attentionSize);

            // Project to Q, K, V
            // We DO NOT wrap these in 'using' because ownership will be transferred to the Backpropagation object
            var Q = input.Multiply(_Wq);
            var K = input.Multiply(_Wk);
            var V = input.Multiply(_Wv);

            // Single-head scaled dot-product attention via the shared mathematics (non-causal: this node
            // attends over the whole sequence; use MultiHeadSelfAttention for causal decoding)
            var (attentionWeights, attention) = AttentionMath.ForwardHead(_lap, Q, K, V, scale, causal: false);

            // output = attention * Wo
            var output = attention.Multiply(_Wo);

            // Backprop object now assumes ownership of Q, K, V, attentionWeights, and attention
            return (this, signal.ReplaceWith(output), () => new Backpropagation(
                this,
                input,
                Q,
                K,
                V,
                attentionWeights,
                attention,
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
            return ("SA", WriteData(WriteTo));
        }

        public override void WriteTo(BinaryWriter writer)
        {
            writer.Write((int)_inputSize);
            writer.Write((int)_attentionSize);
            writer.Write((int)_outputSize);
            _Wq.WriteTo(writer);
            _Wk.WriteTo(writer);
            _Wv.WriteTo(writer);
            _Wo.WriteTo(writer);
        }

        public override void ReadFrom(GraphFactory factory, BinaryReader reader)
        {
            _lap = factory.LinearAlgebraProvider;
            _inputSize = reader.ReadUInt32();
            _attentionSize = reader.ReadUInt32();
            _outputSize = reader.ReadUInt32();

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