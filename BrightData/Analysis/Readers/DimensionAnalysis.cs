using BrightData.Types;

namespace BrightData.Analysis.Readers
{
    /// <summary>
    /// Dimension analysis results
    /// </summary>
    public class DimensionAnalysis : IHaveSize
    {
        internal DimensionAnalysis(MetaData metaData)
        {
            XDimension = metaData.GetNullableValue<uint>(Consts.XDimension);
            YDimension = metaData.GetNullableValue<uint>(Consts.YDimension);
            ZDimension = metaData.GetNullableValue<uint>(Consts.ZDimension);
            NumDistinct = metaData.GetNullableValue<uint>(Consts.NumDistinct);
            Size = metaData.GetOrThrow<uint>(Consts.Size);
        }

        /// <summary>
        /// Max size of the x dimension
        /// </summary>
        public uint? XDimension { get; }

        /// <summary>
        /// Max size of the y dimension
        /// </summary>
        public uint? YDimension { get; }

        /// <summary>
        /// Max size of the z dimension
        /// </summary>
        public uint? ZDimension { get; }

        /// <summary>
        /// Number of distinct size combinations
        /// </summary>
        public uint? NumDistinct { get; }

        /// <summary>
        /// Total size across all dimensions
        /// </summary>
        public uint Size { get; }
    }
}
