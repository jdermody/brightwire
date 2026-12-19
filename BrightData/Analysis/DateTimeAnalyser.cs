using System;
using System.Globalization;
using BrightData.Types;

namespace BrightData.Analysis
{
    /// <summary>
    /// Date time analysis
    /// </summary>
    internal class DateTimeAnalyser : FrequencyAnalyser<DateTime>
    {
        public override void Add(DateTime date)
        {
            if (MinDate == null || date < MinDate)
                MinDate = date;
            if (MaxDate == null || date > MaxDate)
                MaxDate = date;

            // the round-trip format preserves full tick precision, so dates that differ
            // only in sub-second values are counted as distinct in the frequency table
            AddString(date.ToString("o", CultureInfo.InvariantCulture));
        }

        public DateTime? MinDate { get; private set; }
        public DateTime? MaxDate { get; private set; }

        public override void AddObject(object obj)
        {
            // route boxed dates through Add so that min/max and frequency tracking stay
            // consistent with the typed path (and use the invariant format)
            if (obj is DateTime date)
                Add(date);
            else
                base.AddObject(obj);
        }

        public override void WriteTo(MetaData metadata)
        {
            base.WriteTo(metadata);
            metadata.SetIfNotNull(Consts.MinDate, MinDate);
            metadata.SetIfNotNull(Consts.MaxDate, MaxDate);
        }
    }
}
