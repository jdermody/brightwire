using System;
using System.Linq;
using System.Threading.Tasks;
using BrightData;
using BrightData.Types;
using BrightWire.Models.InstanceBased;
using CommunityToolkit.HighPerformance;

namespace BrightWire.InstanceBased.Training
{
    /// <summary>
    /// K Nearest Neighbour classification trainer
    /// </summary>
    internal static class KnnClassificationTrainer
    {
        public static async Task<KNearestNeighbours> Train(IDataTable table)
        {
            var targetColumnIndex = table.GetTargetColumnOrThrow();
            var featureColumnIndices = table.ColumnIndicesOfFeatures().ToArray();
            var vectoriser = await table.GetVectoriser(true, featureColumnIndices);
            var targetColumn = table.GetColumn(targetColumnIndex).ToStringBuffer();
            var featureColumns = table.GetColumns(featureColumnIndices);

            uint offset = 0;
            var input = new float[table.RowCount][];
            await foreach (var block in vectoriser.Vectorise(featureColumns))
                Copy(block, input, ref offset);

            if (offset != table.RowCount)
                throw new ArgumentException($"Expected to vectorise {table.RowCount} rows but produced {offset}", nameof(table));

            return new KNearestNeighbours {
                Instance = input,
                Classification = await targetColumn.ToArray(),
                DataColumns = featureColumnIndices,
                TargetColumn = targetColumnIndex,
                // capture the vectorisation parameters so classifiers can reproduce the exact
                // feature encoding applied to the training instances (eg one hot encoding of
                // categorical columns). Captured after vectorisation completes so that one hot
                // category tables are fully populated.
                VectorisationMetaData = [.. featureColumns.Select((column, i) => CaptureVectorisationMetaData(column, vectoriser.Vectorisers[i]))]
            };

            static void Copy(float[,] vectorised, float[][] input, ref uint offset)
            {
                var span = new Span2D<float>(vectorised);
                for (var i = 0; i < span.Height; i++)
                    input[offset++] = span.GetRowSpan(i).ToArray();
            }

            static MetaData CaptureVectorisationMetaData(IReadOnlyBufferWithMetaData column, ICanVectorise vectoriser)
            {
                var ret = new MetaData();
                ret.Set(Consts.Type, column.DataType.GetBrightDataType());
                vectoriser.WriteTo(ret);
                // OneHotVectoriser.WriteTo does not persist the base type/size keys, so set them
                // explicitly to guarantee the vectorisation can always be reconstructed from this
                // metadata alone
                ret.Set(Consts.VectorisationType, (byte)vectoriser.Type);
                ret.Set(Consts.VectorisationSize, vectoriser.OutputSize);
                return ret;
            }
        }
    }
}