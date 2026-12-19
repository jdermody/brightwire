using BrightData.LinearAlgebra.CostFunctions;
using System.Collections.Generic;
using System.Linq;

namespace BrightData.LinearAlgebra.Clustering
{
    /// <summary>
    /// Non-negative matrix factorisation based clustering
    /// https://en.wikipedia.org/wiki/Non-negative_matrix_factorization
    /// </summary>
    /// <remarks>
    /// The distance metric supplied to <see cref="Cluster"/> is not used: NMF clusters by factorising the
    /// data matrix rather than by comparing vectors pairwise, so only non-negative input data is meaningful.
    /// </remarks>
    internal class NonNegativeMatrixFactorisation(LinearAlgebraProvider<float> lap, uint numIterations, float errorThreshold = 0.001f, ICostFunction<float>? costFunction = null) : IClusteringStrategy
    {
        /// <summary>
        /// Small value added to the denominators of the multiplicative update rules so that a factor that
        /// collapses towards zero cannot produce a division by zero (which would yield infinities or NaNs
        /// that then propagate through every subsequent iteration).
        /// </summary>
        const float DenominatorEpsilon = 1e-6f;

        readonly ICostFunction<float> _costFunction = costFunction ?? new MeanSquaredErrorCostFunction<float>(lap);

        public uint[][] Cluster(IReadOnlyVector<float>[] vectors, uint numClusters, DistanceMetric metric)
        {
            if (vectors.Length == 0 || numClusters == 0)
                return [];

            // create the main matrix
            using var v = lap.CreateMatrixFromRows(vectors);

            // create the weights and features
            var context = lap.Context;
            var weights = lap.CreateMatrix(v.RowCount, numClusters, (_, _) => context.NextRandomFloat());
            var features = lap.CreateMatrix(numClusters, v.ColumnCount, (_, _) => context.NextRandomFloat());

            try {
                // iterate
                var lastCost = float.MaxValue;
                for (var i = 0; i < numIterations; i++) {
                    using var wh = weights.Multiply(features);
                    var cost = DifferenceCost(v, wh);
                    // a NaN cost means the factors have degenerated (e.g. through overflow); stop rather than
                    // spinning through the remaining iterations with meaningless weights
                    if (float.IsNaN(cost) || cost <= errorThreshold || cost > lastCost || (lastCost - cost) < errorThreshold)
                        break;
                    lastCost = cost;

                    using var wT = weights.Transpose();
                    using var wTv = wT.Multiply(v);

                    using var wTw = wT.Multiply(weights);
                    using var wTwf = wTw.Multiply(features);
                    using var fwTv = features.PointwiseMultiply(wTv);
                    wTwf.AddInPlace(DenominatorEpsilon);
                    features.Dispose();
                    features = fwTv.PointwiseDivide(wTwf);
                    // clamp to zero so the factors stay non-negative (the defining property of NMF);
                    // this also sanitises any NaNs to zero
                    features.ConstrainInPlace(0f, null);

                    using var fT = features.Transpose();
                    using var vfT = v.Multiply(fT);

                    using var wf = weights.Multiply(features);
                    using var wffT = wf.Multiply(fT);
                    using var wwn = weights.PointwiseMultiply(vfT);
                    wffT.AddInPlace(DenominatorEpsilon);
                    weights.Dispose();
                    weights = wwn.PointwiseDivide(wffT);
                    weights.ConstrainInPlace(0f, null);
                }

                // weights gives cluster membership - bucket each document by the cluster holding its largest
                // weight. Bucketing by cluster id (rather than grouping) keeps the result indexed from 0 to
                // numClusters - 1 and surfaces unused clusters as empty arrays instead of dropping them.
                var clusters = new List<uint>[numClusters];
                var rows = weights.AllRowsAsReadOnly(false);
                for (var i = 0; i < rows.Length; i++) {
                    var maxIndex = rows[i].GetMinAndMaxValues().MaxIndex;
                    if (maxIndex < numClusters)
                        (clusters[maxIndex] ??= []).Add((uint)i);
                }

                return [.. clusters.Select(c => c?.ToArray() ?? [])];
            }
            finally {
                weights.Dispose();
                features.Dispose();
            }
        }

        float DifferenceCost(IHaveReadOnlyTensorSegment<float> m1, IHaveReadOnlyTensorSegment<float> m2) => _costFunction.Cost(m1.ReadOnlySegment, m2.ReadOnlySegment);
    }
}
