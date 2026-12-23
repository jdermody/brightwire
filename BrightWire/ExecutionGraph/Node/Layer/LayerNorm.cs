using System;
using System.IO;
using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.ExecutionGraph.Node.Layer
{
    /// <summary>
    /// Layer normalisation (per-row / feature-dimension normalisation with learned gain and bias).
    /// https://arxiv.org/abs/1607.06450
    /// </summary>
    /// <remarks>
    /// For a <c>(rows x dModel)</c> signal each row is normalised independently:
    ///   mu_i   = mean_j x[i,j]
    ///   sigma_i = sqrt( mean_j (x[i,j]-mu_i)^2 + eps )
    ///   xHat[i,j] = (x[i,j]-mu_i) / sigma_i
    ///   y[i,j]   = gain[j] * xHat[i,j] + bias[j]
    /// with a fixed <c>eps = 1e-5</c> applied in both the forward and backward passes.
    ///
    /// <para>
    /// Gain and bias are stored as <c>1 x dModel</c> matrices (initialised to 1 and 0 respectively, i.e. an
    /// identity normalisation) so that <see cref="GraphFactory.CreateWeightUpdater"/> applies uniformly to both.
    /// Errors are routed via <see cref="NodeErrorType.Weight"/> (gain) and <see cref="NodeErrorType.Bias"/> (bias),
    /// mirroring <see cref="FeedForward"/>.
    /// </para>
    /// <para>
    /// <b>Gradient reduction convention:</b> the backprop emits <c>dGain</c> and <c>dBias</c> <b>already summed over
    /// rows</b> (not averaged), matching the <c>Convolutional</c> convention rather than <see cref="FeedForward"/>'s
    /// per-row mean. <see cref="ApplyError"/> hands these straight to the optimiser with no further reduction - a
    /// single reduction site. Note a <c>GradientCheck</c> cannot detect a sum-vs-mean convention mismatch (it validates
    /// the local Jacobian, where both sides agree); the convention is therefore enforced by code review against this
    /// documentation.
    /// </para>
    /// </remarks>
    internal class LayerNorm : NodeBase
    {
        /// <summary>
        /// Numerical stabiliser added to the per-row variance before the square root (fixed in forward and backward).
        /// </summary>
        internal const float Epsilon = 1e-5f;

        // Not readonly: deserialization bypasses the constructor (GenericActivator.CreateUninitialized)
        // and ReadFrom must assign these fields.
        LinearAlgebraProvider<float> _lap;
        uint _dModel;
        IMatrix<float> _gain, _bias;
        IGradientDescentOptimisation _updaterGain, _updaterBias;

        /// <summary>
        /// Backpropagation for layer normalisation. Caches the normalised input <c>xHat</c> and the per-row
        /// reciprocal standard deviation from the forward pass (same ownership pattern as SimpleAttention's cached
        /// softmax). Emits <c>dGain</c>/<c>dBias</c> summed over rows and the closed-form input gradient.
        /// </summary>
        class Backpropagation : SingleBackpropagationBase<LayerNorm>
        {
            readonly IMatrix<float> _xHat;      // (rows x dModel), owned
            readonly float[] _invSigma;         // per-row 1/sigma, owned

            public Backpropagation(LayerNorm source, IMatrix<float> xHat, float[] invSigma) : base(source)
            {
                _xHat = xHat;
                _invSigma = invSigma;
            }

            protected override void DisposeMemory(bool isDisposing)
            {
                if (isDisposing)
                    _xHat.Dispose();
            }

            protected override IGraphData Backpropagate(IGraphData errorSignal, IGraphContext context)
            {
                var source = _source;
                var learningContext = context.LearningContext!;
                var lap = source._lap;

                // Do not wrap d_output in 'using' as it may be owned by the errorSignal graph data
                var dY = errorSignal.GetMatrix();
                var rows = dY.RowCount;
                var d = dY.ColumnCount;

                // dGain = sum over rows of (dY * xHat) -> 1 x dModel
                using var dYxHat = dY.PointwiseMultiply(_xHat);
                using var dGainSum = dYxHat.ColumnSums();
                var dGain = lap.CreateMatrix(1, d, (_, j) => dGainSum[j]);

                // dBias = sum over rows of dY -> 1 x dModel
                using var dBiasSum = dY.ColumnSums();
                var dBias = lap.CreateMatrix(1, d, (_, j) => dBiasSum[j]);

                learningContext.AddError(NodeErrorType.Weight, source, dGain);
                learningContext.AddError(NodeErrorType.Bias, source, dBias);

                // Closed-form input gradient:
                //   dX[i,j] = (1/sigma_i) * [ dY[i,j]*gain[j] - mean_j(dY[i,:]*gain)
                //                              - xHat[i,j] * mean_j(dY[i,:]*gain*xHat[i,:]) ]
                // The per-row means are accumulated in the same element loop that applies the gain,
                // avoiding a rows x d broadcast temporary for gain and a second PointwiseMultiply.
                var dYg = dY.Clone();
                var sumDG = new float[rows];
                var sumDGX = new float[rows];
                for (var i = 0; i < rows; i++) {
                    float sum = 0f, sumX = 0f;
                    for (uint j = 0; j < d; j++) {
                        var v = dY[i, j] * source._gain[0, j];
                        dYg[i, j] = v;
                        sum += v;
                        sumX += v * _xHat[i, j];
                    }
                    sumDG[i] = sum;
                    sumDGX[i] = sumX;
                }

                var dX = lap.CreateMatrix(rows, d, (i, j) =>
                    _invSigma[i] * (dYg[i, j] - sumDG[i] / d - _xHat[i, j] * sumDGX[i] / d));
                dYg.Dispose();

                return errorSignal.ReplaceWith(dX);
            }
        }

        /// <summary>
        /// Creates a layer normalisation node with identity initialisation (gain = 1, bias = 0).
        /// </summary>
        /// <param name="lap">Linear algebra provider</param>
        /// <param name="dModel">Feature dimension (the signal's column count)</param>
        /// <param name="updater">Factory for the gain/bias optimisers</param>
        /// <param name="name">Optional name</param>
        /// <param name="id">Optional id</param>
        public LayerNorm(
            LinearAlgebraProvider<float> lap,
            uint dModel,
            Func<IMatrix<float>, IGradientDescentOptimisation> updater,
            string? name = null,
            string? id = null)
            : base(name, id)
        {
            if (dModel == 0)
                throw new ArgumentOutOfRangeException(nameof(dModel), "Model dimension must be at least 1");

            _lap = lap;
            _dModel = dModel;

            // Identity normalisation: gain = 1, bias = 0. Deliberately NOT routed through the factory's
            // GetWeightInitialisation() (which may be Xavier/Gaussian) so the initial transform is the identity.
            _gain = lap.CreateMatrix(1, dModel, (_, _) => 1f);
            _bias = lap.CreateMatrix(1, dModel, (_, _) => 0f);

            _updaterGain = updater(_gain);
            _updaterBias = updater(_bias);
        }

        public uint DModel => _dModel;
        public IMatrix<float> Gain => _gain;
        public IMatrix<float> Bias => _bias;

        public override (NodeBase FromNode, IGraphData Output, Func<IBackpropagate>? BackProp) ForwardSingleStep(
            IGraphData signal, uint channel, IGraphContext context, NodeBase? source)
        {
            var input = signal.GetMatrix();
            if (input.ColumnCount != _dModel)
                throw new ArgumentException($"LayerNorm expected a {_dModel}-column signal but received {input.ColumnCount} columns", nameof(signal));
            var rows = input.RowCount;
            var d = input.ColumnCount;

            // Per-row mean, variance and sigma. The mean is subtracted via the row-broadcast
            // RowSums instead of materialising a rows x d mean matrix, and the per-row division
            // is applied row-by-row - both avoid a full rows x d temporary per forward pass.
            using var rowSums = input.RowSums();
            var centered = input.Clone();
            for (var i = 0; i < rows; i++) {
                var mean = rowSums[i] / d;
                for (uint j = 0; j < d; j++)
                    centered[i, j] -= mean;
            }
            using var centeredSq = centered.Squared();
            using var varSums = centeredSq.RowSums();

            var sigma = new float[rows];
            var invSigma = new float[rows];
            for (var i = 0; i < rows; i++) {
                sigma[i] = (float)Math.Sqrt(varSums[i] / d + Epsilon);
                invSigma[i] = 1f / sigma[i];
            }

            // xHat = centered / sigma (row-wise), then y = gain * xHat + bias broadcast per row.
            var xHat = centered;   // owned by the Backpropagation
            for (var i = 0; i < rows; i++) {
                var inv = invSigma[i];
                for (uint j = 0; j < d; j++)
                    xHat[i, j] *= inv;
            }

            var output = xHat.Clone();
            for (var i = 0; i < rows; i++)
                for (uint j = 0; j < d; j++)
                    output[i, j] = xHat[i, j] * _gain[0, j] + _bias[0, j];

            return (this, signal.ReplaceWith(output), () => new Backpropagation(this, xHat, invSigma));
        }

        public override void ApplyError(NodeErrorType type, ITensor<float> delta, ILearningContext context)
        {
            // The backprop already reduces dGain/dBias over rows (sum, not mean) - a single reduction site.
            // Hand straight to the optimiser without further scaling.
            var d = (IMatrix<float>)delta;
            switch (type) {
                case NodeErrorType.Weight:
                    _updaterGain.Update(_gain, d, context);
                    break;
                case NodeErrorType.Bias:
                    _updaterBias.Update(_bias, d, context);
                    break;
                default:
                    throw new NotImplementedException($"Unknown error type {type}");
            }
        }

        protected override void DisposeInternal(bool isDisposing)
        {
            if (isDisposing) {
                _gain?.Dispose();
                _bias?.Dispose();
                _updaterGain?.Dispose();
                _updaterBias?.Dispose();
            }
        }

        protected override (string Description, byte[] Data) GetInfo()
        {
            return ("LN", WriteData(WriteTo));
        }

        public override void WriteTo(BinaryWriter writer)
        {
            writer.Write(_dModel);
            _gain.WriteTo(writer);
            _bias.WriteTo(writer);
        }

        public override void ReadFrom(GraphFactory factory, BinaryReader reader)
        {
            _lap = factory.LinearAlgebraProvider;
            _dModel = reader.ReadUInt32();

            var gain = factory.Context.ReadMatrixFrom(reader);
            if (_gain == null)
                _gain = gain.Create(_lap);
            else {
                if (gain.RowCount != _gain.RowCount || gain.ColumnCount != _gain.ColumnCount)
                    throw new ArgumentException($"Loaded gain shape {gain.RowCount}x{gain.ColumnCount} does not match the existing gain shape {_gain.RowCount}x{_gain.ColumnCount}");
                gain.CopyTo(_gain);
            }

            var bias = factory.Context.ReadMatrixFrom(reader);
            if (_bias == null)
                _bias = bias.Create(_lap);
            else {
                if (bias.RowCount != _bias.RowCount || bias.ColumnCount != _bias.ColumnCount)
                    throw new ArgumentException($"Loaded bias shape {bias.RowCount}x{bias.ColumnCount} does not match the existing bias shape {_bias.RowCount}x{_bias.ColumnCount}");
                bias.CopyTo(_bias);
            }

            _updaterGain ??= factory.CreateWeightUpdater(_gain);
            _updaterBias ??= factory.CreateWeightUpdater(_bias);
        }
    }
}
