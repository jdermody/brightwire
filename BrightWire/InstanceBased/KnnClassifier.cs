using System;
using System.Linq;
using BrightData;
using BrightData.Buffer.Vectorisation;
using BrightData.DataTable.Rows;
using BrightData.LinearAlgebra;
using BrightWire.Models.InstanceBased;

namespace BrightWire.InstanceBased
{
    /// <summary>
    /// K Nearest Neighbour classifier
    /// </summary>
    /// <remarks>
    /// The classifier holds one vector per training instance - device memory when running on a
    /// GPU linear algebra provider - so dispose it when it is no longer required (it implements
    /// <see cref="IDisposable"/>).
    /// </remarks>
    internal class KnnClassifier : IRowClassifier, IDisposable
    {
        /// <summary>
        /// Floor applied to neighbour distances before inverting them into weights, so that an
        /// exact match (zero distance) produces a large but finite weight rather than infinity
        /// </summary>
        const float DistanceEpsilon = 1e-6f;

        readonly LinearAlgebraProvider<float> _lap;
        readonly IVector<float>[] _instance;
        readonly string[] _classification;
        readonly uint[] _dataColumns;
        readonly DistanceMetric _distanceMetric;
        readonly uint _k;
        readonly VectorisationModel? _vectorisation;
        bool _disposed;

        public KnnClassifier(LinearAlgebraProvider<float> lap, KNearestNeighbours model, uint k, DistanceMetric distanceMetric = DistanceMetric.Euclidean)
        {
            if (model.Instance.Length != model.Classification.Length)
                throw new ArgumentException($"Expected {model.Instance.Length} instances to match {model.Classification.Length} classifications", nameof(model));

            _k = k;
            _lap = lap;
            _distanceMetric = distanceMetric;
            // snapshot the model so later mutations are not observed by this classifier
            _classification = (string[])model.Classification.Clone();
            _dataColumns = (uint[])model.DataColumns.Clone();

            // reconstruct the training-time vectorisation so inference rows are encoded exactly
            // as the training instances were (eg one hot encoding of categorical columns)
            var vectorisationMetaData = model.VectorisationMetaData;
            if (vectorisationMetaData is { Length: > 0 }) {
                if (vectorisationMetaData.Length != _dataColumns.Length)
                    throw new ArgumentException($"Expected {_dataColumns.Length} vectorisation metadata entries to match the feature columns", nameof(model));
                _vectorisation = vectorisationMetaData.GetVectoriser();
                _vectorisation.SourceColumnIndices = _dataColumns;
            }

            long expectedFeatureCount = _vectorisation?.OutputSize ?? (long)_dataColumns.Length;
            if (model.Instance.Length > 0 && model.Instance[0].Length != expectedFeatureCount)
                throw new ArgumentException($"Expected instance vectors of length {expectedFeatureCount} to match the feature encoding but found {model.Instance[0].Length}", nameof(model));

            _instance = new IVector<float>[model.Instance.Length];
            for (int i = 0, len = model.Instance.Length; i < len; i++)
                _instance[i] = lap.CreateVector(model.Instance[i]);
        }

        public (string Label, float Weight)[] Classify(GenericTableRow row)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(KnnClassifier));

            // encode the features into a vector
            var features = EncodeFeatures(row);

            // find the k closest neighbours and score the results based on proximity to rank the
            // classifications - the result is fully materialised inside the using scopes so that
            // no lazily enumerated sequence can observe a disposed vector
            using var vector = _lap.CreateVector(features);
            using var distances = vector.FindDistances(_instance, _distanceMetric);
            var take = (int)Math.Min(_k, (uint)int.MaxValue);
            return distances.Segment.Values
                .Zip(_classification, (s, l) => (Label: l, Score: s))
                .OrderBy(d => d.Score)
                .Take(take)
                .GroupBy(d => d.Label)
                .Select(g => (g.Key, g.Sum(d => 1f / Math.Max(d.Score, DistanceEpsilon))))
                .ToArray();
        }

        float[] EncodeFeatures(GenericTableRow row)
        {
            if (_vectorisation is not null)
                return _vectorisation.Vectorise(row);

            // fallback for models without vectorisation metadata - read each feature column as a
            // raw float, which is only consistent with training when every feature column
            // vectorises to a single float (numeric or boolean columns)
            var features = new float[_dataColumns.Length];
            for (var i = 0; i < features.Length; i++)
                features[i] = row.Get<float>(_dataColumns[i]);
            return features;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            foreach (var instance in _instance)
                instance.Dispose();
        }
    }
}