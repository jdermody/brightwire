using BrightData.Types;

namespace BrightData.Analysis
{
    /// <summary>
    /// String analysis
    /// </summary>
    internal class StringAnalyser(uint writeCount = Consts.MaxWriteCount) : FrequencyAnalyser<string>(writeCount)
    {
        uint _minLength = uint.MaxValue, _maxLength = uint.MinValue;

        public override void Add(string? str)
        {
            if (str != null) {
                base.Add(str);
                var len = (uint)str.Length;
                if (len < _minLength)
                    _minLength = len;
                if (len > _maxLength)
                    _maxLength = len;
            }
        }

        public override void WriteTo(MetaData metadata)
        {
            base.WriteTo(metadata);
            // the length sentinels cannot act as reliable guards - for example a longest
            // length of zero is indistinguishable from "nothing observed", so write both
            // lengths only when at least one string was actually seen
            if (Total > 0) {
                metadata.Set(Consts.MinLength, _minLength);
                metadata.Set(Consts.MaxLength, _maxLength);
            }
        }
    }
}
