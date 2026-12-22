using System;
using BrightData;
using BrightData.LinearAlgebra;

namespace BrightWire.ExecutionGraph.Node.Attention
{
    /// <summary>
    /// Shared scaled dot-product attention mathematics used by <see cref="SelfAttention"/> and
    /// <see cref="MultiHeadSelfAttention"/>. All matrices returned by this class are owned by the caller
    /// (and must be disposed) unless documented otherwise; input matrices are borrowed.
    /// </summary>
    /// <remarks>
    /// Matrix layout conventions (consistent with FeedForward): projections are stored as
    /// (inputSize x outputSize) matrices and applied as input.Multiply(weight).
    /// </remarks>
    internal static class AttentionMath
    {
        /// <summary>
        /// Value written to causally masked score positions. Large enough that softmax (which subtracts the
        /// row maximum before exponentiating) underflows it to exactly zero, yet finite so no NaNs can be
        /// produced by downstream arithmetic. The diagonal is never masked, so every row always has at
        /// least one finite score.
        /// </summary>
        internal const float CausalMaskValue = -1e30f;

        /// <summary>
        /// Extracts a contiguous block of columns as a new matrix (a copy).
        /// </summary>
        /// <param name="lap">Linear algebra provider used to create the result</param>
        /// <param name="source">Matrix to slice</param>
        /// <param name="start">Index of the first column to copy</param>
        /// <param name="width">Number of columns to copy</param>
        /// <returns>A new (source.RowCount x width) matrix owned by the caller</returns>
        internal static IMatrix<float> SliceColumns(LinearAlgebraProvider<float> lap, IMatrix<float> source, uint start, uint width)
            => lap.CreateMatrix(source.RowCount, width, (i, j) => source[i, start + j]);

        /// <summary>
        /// Concatenates matrices column-wise (left to right), the inverse of repeated <see cref="SliceColumns"/>.
        /// The parts are consumed: every input is disposed and the returned matrix is owned by the caller.
        /// A single part is returned as-is (it becomes the result rather than being disposed).
        /// </summary>
        /// <param name="parts">Matrices to concatenate; all must have the same row count</param>
        /// <returns>A new matrix owned by the caller</returns>
        internal static IMatrix<float> ConcatColumns(IMatrix<float>[] parts)
        {
            if (parts.Length == 0)
                throw new ArgumentException("At least one part is required", nameof(parts));
            if (parts.Length == 1)
                return parts[0];
            // ConcatRight copies into a fresh matrix, so each accumulator (parts[0] on the first
            // iteration, intermediates thereafter) can be disposed as soon as it has been read.
            var ret = parts[0];
            for (var i = 1; i < parts.Length; i++) {
                var next = ret.ConcatRight(parts[i]);
                ret.Dispose();
                ret = next;
            }
            for (var i = 1; i < parts.Length; i++)
                parts[i].Dispose();
            return ret;
        }

        /// <summary>
        /// Applies a mask to a score matrix. With <paramref name="blockSize"/> == 0 the mask is global:
        /// every position (i, j) with j > i is set to <see cref="CausalMaskValue"/> when
        /// <paramref name="causal"/> (softmax then produces zero attention weight on future positions).
        /// With <paramref name="blockSize"/> > 0 the mask is block-diagonal: positions in different
        /// stacked samples (i / blockSize != j / blockSize) are always masked - sample isolation applies
        /// whether or not the attention is causal, so a non-causal encoder over a stacked mini-batch
        /// still never attends across sample boundaries. Within a sample, positions after i are masked
        /// only when <paramref name="causal"/> is true.
        /// </summary>
        /// <param name="scores">Score matrix to mask in place</param>
        /// <param name="causal">True to also mask future positions within each sample</param>
        /// <param name="blockSize">Positions per stacked sample; 0 for a single (unstacked) sequence</param>
        internal static void ApplyMask(IMatrix<float> scores, bool causal, uint blockSize = 0)
        {
            if (blockSize == 0) {
                if (!causal)
                    return;
                for (uint i = 0; i < scores.RowCount; i++) {
                    for (uint j = i + 1; j < scores.ColumnCount; j++)
                        scores[i, j] = CausalMaskValue;
                }
                return;
            }

            for (uint i = 0; i < scores.RowCount; i++) {
                var sample = i / blockSize;
                var local = i % blockSize;
                for (uint j = 0; j < scores.ColumnCount; j++) {
                    if (j / blockSize != sample || (causal && j % blockSize > local))
                        scores[i, j] = CausalMaskValue;
                }
            }
        }

        /// <summary>
        /// Causal-only convenience wrapper over <see cref="ApplyMask"/>.
        /// </summary>
        /// <param name="scores">Score matrix to mask in place</param>
        /// <param name="blockSize">Positions per stacked sample; 0 for a single (unstacked) sequence</param>
        internal static void ApplyCausalMask(IMatrix<float> scores, uint blockSize = 0) => ApplyMask(scores, causal: true, blockSize);

        /// <summary>
        /// Forward pass for a single attention head:
        /// scores = (Q * K^T) * scale, optionally causally masked, weights = softmax(scores) per row,
        /// attention = weights * V.
        /// </summary>
        /// <param name="lap">Linear algebra provider</param>
        /// <param name="q">Query matrix (seq x headDim), borrowed</param>
        /// <param name="k">Key matrix (seq x headDim), borrowed</param>
        /// <param name="v">Value matrix (seq x headDim), borrowed</param>
        /// <param name="scale">Scaling factor, typically 1 / sqrt(headDim)</param>
        /// <param name="causal">True to mask future positions before the softmax</param>
        /// <param name="blockSize">Positions per stacked sample; when > 0, samples are isolated from each other (causal or not)</param>
        /// <returns>(attentionWeights, attention) - both owned by the caller. attentionWeights is
        /// (seq x seq); attention is (seq x headDim).</returns>
        internal static (IMatrix<float> AttentionWeights, IMatrix<float> Attention) ForwardHead(
            LinearAlgebraProvider<float> lap, IMatrix<float> q, IMatrix<float> k, IMatrix<float> v, float scale, bool causal, uint blockSize = 0)
        {
            using var kT = k.Transpose();
            using var scores = q.Multiply(kT);
            scores.MultiplyInPlace(scale);
            if (causal || blockSize > 0)
                ApplyMask(scores, causal, blockSize);

            var softmaxSegments = scores.SoftmaxPerRow();
            var attentionWeights = lap.CreateMatrix(scores.RowCount, scores.ColumnCount, (i, j) => softmaxSegments[i][j]);
            foreach (var segment in softmaxSegments)
                segment.Dispose();

            var attention = attentionWeights.Multiply(v);
            return (attentionWeights, attention);
        }

        /// <summary>
        /// Backward pass for a single attention head. Given the gradient with respect to the head's attention
        /// output, computes the gradients with respect to Q, K and V using the softmax Jacobian:
        /// d_scores = weights * (d_weights - rowSums(weights * d_weights)) * scale.
        /// Positions with zero attention weight (including causally masked ones) automatically receive zero
        /// gradient, so no special-casing of the mask is required here.
        /// </summary>
        /// <param name="dAttention">Gradient with respect to the attention output (seq x headDim), borrowed</param>
        /// <param name="attentionWeights">Softmax weights produced by <see cref="ForwardHead"/> (seq x seq), borrowed</param>
        /// <param name="q">Query matrix (seq x headDim), borrowed</param>
        /// <param name="k">Key matrix (seq x headDim), borrowed</param>
        /// <param name="v">Value matrix (seq x headDim), borrowed</param>
        /// <param name="scale">Scaling factor used in the forward pass</param>
        /// <returns>(dQ, dK, dV) - all owned by the caller, each (seq x headDim)</returns>
        internal static (IMatrix<float> DQ, IMatrix<float> DK, IMatrix<float> DV) BackwardHead(
            IMatrix<float> dAttention, IMatrix<float> attentionWeights, IMatrix<float> q, IMatrix<float> k, IMatrix<float> v, float scale)
        {
            // d_weights = d_attention * V^T
            using var vT = v.Transpose();
            using var dWeights = dAttention.Multiply(vT);

            // d_V = weights^T * d_attention
            using var weightsT = attentionWeights.Transpose();
            var dV = weightsT.Multiply(dAttention);

            // Softmax Jacobian: d_scores = weights * (d_weights - rowSums(weights * d_weights)), then chain
            // through the scale factor (scores were multiplied by scale before the softmax).
            using var weightsDotD = attentionWeights.PointwiseMultiply(dWeights);
            using var rowSums = weightsDotD.RowSums();
            dWeights.SubtractRowVector(rowSums.Segment);
            using var dScores = attentionWeights.PointwiseMultiply(dWeights);
            dScores.MultiplyInPlace(scale);

            // d_Q = d_scores * K ; d_K = d_scores^T * Q
            using var dScoresT = dScores.Transpose();
            var dQ = dScores.Multiply(k);
            var dK = dScoresT.Multiply(q);

            return (dQ, dK, dV);
        }
    }
}
