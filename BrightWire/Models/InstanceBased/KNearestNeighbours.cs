using System.IO;
using BrightData;
using BrightData.LinearAlgebra;
using BrightData.Types;
using BrightWire.Helper;
using BrightWire.InstanceBased;

namespace BrightWire.Models.InstanceBased
{
    /// <summary>
    /// K Nearest Neighbour Model
    /// </summary>
    public class KNearestNeighbours : IAmSerializable
    {
        /// <summary>
        /// The list of vectors to match against
        /// </summary>
        public float[][] Instance { get; set; } = [];

        /// <summary>
        /// The corresponding list of classifications
        /// </summary>
        public string[] Classification { get; set; } = [];

        /// <summary>
        /// The vector indexes to use to encode a data table row as a vector
        /// </summary>
        public uint[] DataColumns { get; set; } = [];

        /// <summary>
        /// The vector indexes to use to encode the other column(s) as a classification target
        /// </summary>
        public uint TargetColumn { get; set; }

        /// <summary>
        /// Vectorisation metadata for each feature column (see <see cref="DataColumns"/>), captured
        /// during training. Classifiers use it to encode inference rows exactly as the training
        /// instances were encoded (eg one hot encoding of categorical columns). Models constructed
        /// without this metadata fall back to reading feature columns as raw floats, which is only
        /// consistent with training when every feature column vectorises to a single float.
        /// </summary>
        public MetaData[]? VectorisationMetaData { get; set; }

        /// <summary>
        /// Creates a classifier from this model
        /// </summary>
        /// <param name="lap">The linear algebra provider</param>
        /// <param name="k">The number of instances to consider</param>
        /// <param name="distanceMetric">The distance metric to compare each row with each instance</param>
        /// <remarks>
        /// The classifier snapshots the model's instances, classifications and vectorisation at
        /// creation time; later mutations to this model are not observed by classifiers that have
        /// already been created from it.
        /// </remarks>
        public IRowClassifier CreateClassifier(LinearAlgebraProvider<float> lap, uint k, DistanceMetric distanceMetric = DistanceMetric.Euclidean)
        {
            return new KnnClassifier(lap, this, k, distanceMetric);
        }

        /// <inheritdoc />
        public void WriteTo(BinaryWriter writer) => ModelSerialisation.WriteTo(this, writer);

        /// <inheritdoc />
        public void Initialize(BrightDataContext context, BinaryReader reader) => ModelSerialisation.ReadFrom(context, reader, this);
    }
}
