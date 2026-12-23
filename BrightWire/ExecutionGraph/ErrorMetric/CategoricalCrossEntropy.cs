using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.ExecutionGraph.ErrorMetric
{
    /// <summary>
    /// Categorical (softmax) cross entropy error for multi-class classification
    /// https://en.wikipedia.org/wiki/Cross_entropy#Cross-entropy_loss_function_and_logistic_regression
    /// </summary>
    /// <remarks>
    /// The loss math is delegated to the categorical cross entropy cost function so that there is a
    /// single definition of the multi-class loss across the library. The output vector must have
    /// exactly numClasses values (e.g. a softmax activation over the classes). NaNs are deliberately
    /// not sanitised - they propagate so that degenerated networks can be detected by callers.
    /// </remarks>
    internal class CategoricalCrossEntropy : IErrorMetric
    {
        /// <summary>
        /// Creates a masked variant: rows of the target whose entries all sum to zero are ignored —
        /// their error-signal rows are zeroed, so gradient flows only through unmasked rows. This is
        /// the BrightWire equivalent of PyTorch's <c>ignore_index</c> for prompt masking in SFT: mark
        /// prompt rows as all-zero targets and only the completion rows train. Use the unmasked
        /// constructor for ordinary next-token training.
        /// </summary>
        /// <param name="lap">Linear algebra provider used for the scalar cost evaluation</param>
        /// <param name="numClasses">Number of classes (the size of each sample's output vector)</param>
        public static IErrorMetric Masked(LinearAlgebraProvider<float> lap, uint numClasses)
            => new MaskedCategoricalCrossEntropy(lap, numClasses);

        /// <summary>
        /// Masked categorical cross entropy: all-zero target rows contribute no error signal.
        /// </summary>
        sealed class MaskedCategoricalCrossEntropy(LinearAlgebraProvider<float> lap, uint numClasses) : CategoricalCrossEntropy(lap, numClasses)
        {
            public override IMatrix<float> CalculateErrorSignal(IMatrix<float> output, IMatrix<float> targetOutput)
            {
                // Do not wrap in 'using': the signal is returned to the caller, so disposing
                // it here would return its pooled segment to ArrayPool while the caller
                // still needs to read it.
                var signal = base.CalculateErrorSignal(output, targetOutput);
                // Zero the signal row wherever the target row is all-zero (masked). The check is on
                // the target itself, not on the signal, so a legitimately small signal survives.
                for (uint i = 0; i < targetOutput.RowCount; i++) {
                    float sum = 0f;
                    for (uint j = 0; j < targetOutput.ColumnCount; j++)
                        sum += targetOutput[i, j];
                    if (sum == 0f)
                        for (uint j = 0; j < targetOutput.ColumnCount; j++)
                            signal[i, j] = 0f;
                }
                return signal;
            }
        }
        // Scalar evaluation runs on the host with a dedicated CPU provider: these overloads score
        // individual vectors while testing, and pushing tiny vectors through the GPU would cost more
        // in host/device copies and kernel launches than the math itself. The cost function class is
        // unchanged, so the loss keeps a single definition across the library.
        readonly LinearAlgebraProvider<float> _hostLap;
        readonly ICostFunction<float> _costFunction;

        public CategoricalCrossEntropy(LinearAlgebraProvider<float> lap, uint numClasses)
        {
            _hostLap = new LinearAlgebraProvider<float>(lap.Context);
            _costFunction = _hostLap.CreateCategoricalCrossEntropyCostFunction(numClasses);
        }

        public virtual IMatrix<float> CalculateErrorSignal(IMatrix<float> output, IMatrix<float> targetOutput)
        {
            // Per-element error signal: identical to the cost function's gradient (target - output)
            return targetOutput.Subtract(output);
        }

        public float Compute(IReadOnlyVector<float> output, IReadOnlyVector<float> targetOutput)
        {
            using var outputSegment = _hostLap.CreateSegment(output.ReadOnlySegment);
            using var targetSegment = _hostLap.CreateSegment(targetOutput.ReadOnlySegment);
            return _costFunction.Cost(outputSegment, targetSegment);
        }

        public float Compute(float[] output, float[] targetOutput)
        {
            using var outputSegment = _hostLap.CreateSegment(output);
            using var targetSegment = _hostLap.CreateSegment(targetOutput);
            return _costFunction.Cost(outputSegment, targetSegment);
        }

        public bool DisplayAsPercentage => false;
    }
}