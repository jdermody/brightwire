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
        /// Extracts contiguous blocks of columns directly from a projected Q/K/V matrix, in one
        /// allocation per head, instead of slicing the full projection and then concatenating the
        /// head attentions back together. The head matrices are the same copies <see cref="SliceColumns"/>
        /// would produce; use this when the caller needs every head slice (e.g. MultiHeadSelfAttention
        /// forward) and the full projection is about to be disposed anyway.
        /// </summary>
        internal static IMatrix<float>[] SliceHeads(LinearAlgebraProvider<float> lap, IMatrix<float> source, uint numHeads)
        {
            var headDim = source.ColumnCount / numHeads;
            var heads = new IMatrix<float>[numHeads];
            for (var h = 0; h < numHeads; h++)
                heads[h] = SliceColumns(lap, source, (uint)(h * headDim), headDim);
            return heads;
        }

        /// <summary>
        /// Concatenates matrices column-wise (left to right), the inverse of repeated <see cref="SliceColumns"/>.
        /// The parts are consumed: every input is disposed and the returned matrix is owned by the caller.
        /// A single part is returned as-is (it becomes the result rather than being disposed).
        /// The result is allocated once (one element-wise copy pass) rather than via repeated
        /// <c>ConcatRight</c> chains, which would copy the growing prefix on every head.
        /// </summary>
        /// <param name="lap">Linear algebra provider used to create the result</param>
        /// <param name="parts">Matrices to concatenate; all must have the same row count</param>
        /// <returns>A new matrix owned by the caller</returns>
        internal static IMatrix<float> ConcatColumns(LinearAlgebraProvider<float> lap, IMatrix<float>[] parts)
        {
            if (parts.Length == 0)
                throw new ArgumentException("At least one part is required", nameof(parts));
            if (parts.Length == 1)
                return parts[0];
            var rows = parts[0].RowCount;
            var totalCols = 0u;
            foreach (var part in parts) {
                if (part.RowCount != rows)
                    throw new ArgumentException("All parts must have the same row count", nameof(parts));
                totalCols += part.ColumnCount;
            }
            var ret = lap.CreateMatrix(rows, totalCols, (i, j) => {
                var offset = 0u;
                for (var p = 0; p < parts.Length; p++) {
                    if (j < offset + parts[p].ColumnCount)
                        return parts[p][i, j - offset];
                    offset += parts[p].ColumnCount;
                }
                throw new InvalidOperationException("Column index out of range");
            });
            foreach (var part in parts)
                part.Dispose();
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
        /// <remarks>
        /// When <paramref name="blockSize"/> is greater than 0, the stacked samples are processed one
        /// sample at a time: samples never attend to each other, so running the whole stacked batch as
        /// one sequence would build (and softmax) a rows x rows score matrix whose cross-sample entries
        /// are all masked out anyway. Chunking keeps the cost linear in the number of samples
        /// (blockSize^2 per sample) instead of quadratic in the total row count. The returned
        /// attentionWeights is still (rows x rows), with exactly zero weight on cross-sample
        /// positions, matching what the masked whole-batch computation produced.
        /// </remarks>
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
            if (blockSize > 0 && q.RowCount > blockSize) {
                var rows = q.RowCount;
                var cols = q.ColumnCount;
                var attentionWeights = lap.CreateMatrix(rows, rows, true);
                var attention = lap.CreateMatrix(rows, cols, true);
                for (uint start = 0; start < rows; start += blockSize) {
                    var count = Math.Min(blockSize, rows - start);
                    using var qChunk = lap.CreateMatrix(count, cols, (i, j) => q[start + i, j]);
                    using var kChunk = lap.CreateMatrix(count, cols, (i, j) => k[start + i, j]);
                    using var vChunk = lap.CreateMatrix(count, cols, (i, j) => v[start + i, j]);
                    var (chunkWeights, chunkAttention) = ForwardHead(lap, qChunk, kChunk, vChunk, scale, causal, 0);
                    using (chunkWeights)
                    using (chunkAttention) {
                        for (uint i = 0; i < count; i++)
                            for (uint j = 0; j < count; j++)
                                attentionWeights[start + i, start + j] = chunkWeights[i, j];
                        for (uint i = 0; i < count; i++)
                            for (uint j = 0; j < cols; j++)
                                attention[start + i, j] = chunkAttention[i, j];
                    }
                }
                return (attentionWeights, attention);
            }

            using var kT = k.Transpose();
            using var scores = q.Multiply(kT);
            scores.MultiplyInPlace(scale);
            if (causal)
                ApplyMask(scores, causal, 0);

            var softmaxSegments = scores.SoftmaxPerRow();
            var weights = lap.CreateMatrix(scores.RowCount, scores.ColumnCount, (i, j) => softmaxSegments[i][j]);
            foreach (var segment in softmaxSegments)
                segment.Dispose();

            var attentionResult = weights.Multiply(v);
            return (weights, attentionResult);
        }

        /// <summary>
        /// Incremental (KV-cache) forward for a single attention head: the caller supplies the new
        /// query row(s) plus the already-cached K/V rows for every prior position, and gets back the
        /// attention output for the new rows only. This is the primitive a KV-cache generation loop
        /// needs — each step costs O(past × headDim) instead of recomputing the whole sequence.
        /// </summary>
        /// <remarks>
        /// Only the first <paramref name="pastCount"/> columns are cache; the new rows attend to
        /// themselves and to each other in order, and future new rows are masked (see the loop
        /// below), so multi-row steps are causal too. The engine-level KV-cache (carrying K/V
        /// across <c>Execute</c> calls) is deliberately not wired here — positional embeddings are a
        /// per-block function of absolute position and the block is stateless between runs, so a
        /// cache would need an explicit reset protocol and position bookkeeping. This primitive is
        /// the verified maths; wiring it into <c>MultiHeadSelfAttention</c> is a follow-up once a
        /// stateful generation API exists.
        /// </remarks>
        /// <param name="lap">Linear algebra provider</param>
        /// <param name="q">New query row(s) (newRows x headDim), borrowed</param>
        /// <param name="cachedK">Cached key rows for all prior positions plus the new row(s) (past + newRows x headDim), borrowed</param>
        /// <param name="cachedV">Cached value rows, same shape as <paramref name="cachedK"/>, borrowed</param>
        /// <param name="scale">Scaling factor, typically 1 / sqrt(headDim)</param>
        /// <param name="pastCount">Number of cached rows that precede the new row(s)</param>
        /// <returns>The attention output for the new row(s) only (newRows x headDim), owned by the caller</returns>
        internal static IMatrix<float> ForwardHeadIncremental(
            LinearAlgebraProvider<float> lap, IMatrix<float> q, IMatrix<float> cachedK, IMatrix<float> cachedV, float scale, uint pastCount)
        {
            if (q.RowCount == 0)
                throw new ArgumentException("At least one query row is required", nameof(q));
            if (cachedK.RowCount != pastCount + q.RowCount || cachedV.RowCount != cachedK.RowCount)
                throw new ArgumentException("Cached K/V must contain pastCount + q.RowCount rows", nameof(cachedK));
            using var kT = cachedK.Transpose();
            using var scores = q.Multiply(kT);
            scores.MultiplyInPlace(scale);
            // Only the first pastCount columns are cache; the new rows attend to themselves and to
            // each other in order. Mask future new rows (j > i + pastCount) so multi-row steps are
            // causal too.
            for (uint i = 0; i < scores.RowCount; i++)
                for (uint j = pastCount + i + 1; j < scores.ColumnCount; j++)
                    scores[i, j] = CausalMaskValue;
            var softmaxSegments = scores.SoftmaxPerRow();
            var weights = lap.CreateMatrix(scores.RowCount, scores.ColumnCount, (i, j) => softmaxSegments[i][j]);
            foreach (var segment in softmaxSegments)
                segment.Dispose();
            return weights.Multiply(cachedV);
        }

        /// <summary>
        /// Backward pass for a single attention head. Given the gradient with respect to the head's attention
        /// output, computes the gradients with respect to Q, K and V using the softmax Jacobian:
        /// d_scores = weights * (d_weights - rowSums(weights * d_weights)) * scale.
        /// Positions with zero attention weight (including causally masked ones) automatically receive zero
        /// gradient, so no special-casing of the mask is required here.
        /// </summary>
        /// <remarks>
        /// When <paramref name="blockSize"/> is greater than 0 and the input is a stacked batch, the
        /// backward pass is chunked per sample exactly as <see cref="ForwardHead"/> is: the weights
        /// matrix has exactly zero weight on cross-sample positions, so every seq x seq intermediate
        /// (d_weights, d_V, d_scores) would be zero outside each sample's block. Chunking keeps the
        /// cost linear in the number of samples instead of quadratic in the total row count.
        /// </remarks>
        /// <param name="lap">Linear algebra provider</param>
        /// <param name="dAttention">Gradient with respect to the attention output (seq x headDim), borrowed</param>
        /// <param name="attentionWeights">Softmax weights produced by <see cref="ForwardHead"/> (seq x seq), borrowed</param>
        /// <param name="q">Query matrix (seq x headDim), borrowed</param>
        /// <param name="k">Key matrix (seq x headDim), borrowed</param>
        /// <param name="v">Value matrix (seq x headDim), borrowed</param>
        /// <param name="scale">Scaling factor used in the forward pass</param>
        /// <param name="blockSize">Positions per stacked sample; when > 0 and the row count exceeds it, the backward pass is chunked per sample</param>
        /// <returns>(dQ, dK, dV) - all owned by the caller, each (seq x headDim)</returns>
        internal static (IMatrix<float> DQ, IMatrix<float> DK, IMatrix<float> DV) BackwardHead(
            LinearAlgebraProvider<float> lap, IMatrix<float> dAttention, IMatrix<float> attentionWeights, IMatrix<float> q, IMatrix<float> k, IMatrix<float> v, float scale, uint blockSize = 0)
        {
            if (blockSize > 0 && dAttention.RowCount > blockSize) {
                var rows = dAttention.RowCount;
                var cols = q.ColumnCount;
                var dQ = lap.CreateMatrix(rows, cols, true);
                var dK = lap.CreateMatrix(rows, cols, true);
                var dV = lap.CreateMatrix(rows, cols, true);
                for (uint start = 0; start < rows; start += blockSize) {
                    var count = Math.Min(blockSize, rows - start);
                    using var dAttnChunk = lap.CreateMatrix(count, cols, (i, j) => dAttention[start + i, j]);
                    using var weightsChunk = lap.CreateMatrix(count, count, (i, j) => attentionWeights[start + i, start + j]);
                    using var qChunk = lap.CreateMatrix(count, cols, (i, j) => q[start + i, j]);
                    using var kChunk = lap.CreateMatrix(count, cols, (i, j) => k[start + i, j]);
                    using var vChunk = lap.CreateMatrix(count, cols, (i, j) => v[start + i, j]);
                    var (dQChunk, dKChunk, dVChunk) = BackwardHead(lap, dAttnChunk, weightsChunk, qChunk, kChunk, vChunk, scale, 0);
                    using (dQChunk)
                    using (dKChunk)
                    using (dVChunk) {
                        for (uint i = 0; i < count; i++)
                            for (uint j = 0; j < cols; j++) {
                                dQ[start + i, j] = dQChunk[i, j];
                                dK[start + i, j] = dKChunk[i, j];
                                dV[start + i, j] = dVChunk[i, j];
                            }
                    }
                }
                return (dQ, dK, dV);
            }

            // d_weights = d_attention * V^T
            using var vT = v.Transpose();
            using var dWeights = dAttention.Multiply(vT);

            // d_V = weights^T * d_attention
            using var weightsT = attentionWeights.Transpose();
            var dVResult = weightsT.Multiply(dAttention);

            // Softmax Jacobian: d_scores = weights * (d_weights - rowSums(weights * d_weights)), then chain
            // through the scale factor (scores were multiplied by scale before the softmax).
            using var weightsDotD = attentionWeights.PointwiseMultiply(dWeights);
            using var rowSums = weightsDotD.RowSums();
            dWeights.SubtractRowVector(rowSums.Segment);
            using var dScores = attentionWeights.PointwiseMultiply(dWeights);
            dScores.MultiplyInPlace(scale);

            // d_Q = d_scores * K ; d_K = d_scores^T * Q
            using var dScoresT = dScores.Transpose();
            var dQResult = dScores.Multiply(k);
            var dKResult = dScoresT.Multiply(q);

            return (dQResult, dKResult, dVResult);
        }
    }
}
