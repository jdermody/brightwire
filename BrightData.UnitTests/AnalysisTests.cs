using System;
using System.Globalization;
using System.Linq;
using BrightData.Analysis;
using BrightData.Types;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    public class AnalysisTests
    {
        [Fact]
        public void DateAnalysis()
        {
            var d1 = new DateTime(2020, 1, 1);
            var d2 = new DateTime(2020, 2, 1);
            var analysis = new[] { d1, d2, d2 }.Analyze();

            analysis.MinDate.Should().Be(d1);
            analysis.MaxDate.Should().Be(d2);
            analysis.MostFrequent.Should().Be(d2.ToString("o", CultureInfo.InvariantCulture));
            analysis.NumDistinct.Should().Be(2);
            analysis.Total.Should().Be(3);
        }

        [Fact]
        public void DateAnalysisNoMostFrequent()
        {
            var d1 = new DateTime(2020, 1, 1);
            var d2 = new DateTime(2020, 2, 1);
            var analysis = new[] { d1, d2 }.Analyze();

            analysis.MinDate.Should().Be(d1);
            analysis.MaxDate.Should().Be(d2);
            analysis.MostFrequent.Should().BeNull();
            analysis.NumDistinct.Should().Be(2);
            analysis.Total.Should().Be(2);
        }

        [Fact]
        public void IntegerAnalysis()
        {
            var analysis = new[] { 1, 2, 3 }.AnalyzeAsDoubles();
            analysis.Min.Should().Be(1);
            analysis.Max.Should().Be(3);
            analysis.Median.Should().Be(2);
            analysis.NumDistinct.Should().Be(3);
            analysis.Count.Should().Be(3);
            analysis.SampleStdDev.Should().Be(1);
        }

        [Fact]
        public void IntegerAnalysis2()
        {
            var analysis = new[] { 1, 2, 2, 3 }.AnalyzeAsDoubles();
            analysis.Min.Should().Be(1);
            analysis.Max.Should().Be(3);
            analysis.Median.Should().Be(2);
            analysis.NumDistinct.Should().Be(3);
            analysis.Mode.Should().Be(2);
            analysis.Count.Should().Be(4);
        }

        [Fact]
        public void StringAnalysis()
        {
            var analysis = new[] { "a", "ab", "abc" }.Analyze();
            analysis.MinLength.Should().Be(1);
            analysis.MaxLength.Should().Be(3);
            analysis.NumDistinct.Should().Be(3);
            analysis.Total.Should().Be(3);
        }

        [Fact]
        public void StringAnalysis2()
        {
            var analysis = new[] { "a", "ab", "ab", "abc" }.Analyze();
            analysis.MinLength.Should().Be(1);
            analysis.MaxLength.Should().Be(3);
            analysis.NumDistinct.Should().Be(3);
            analysis.MostFrequent.Should().Be("ab");
            analysis.Total.Should().Be(4);
        }

        [Fact]
        public void IndexAnalysis()
        {
            var analysis = new IHaveIndices[] {
                IndexList.Create(1, 2, 3),
                IndexList.Create(4, 5, 6),
            }.Analyze();
            analysis.MinIndex.Should().Be(1);
            analysis.MaxIndex.Should().Be(6);
            analysis.NumDistinct.Should().Be(6);
        }

        [Fact]
        public void IndexAnalysis2()
        {
            using var context = new BrightDataContext();
            var analysis = new IHaveIndices[] {
                IndexList.Create(1, 2, 3),
                WeightedIndexList.Create((4, 1f), (5, 2f), (6, 3f)),
            }.Analyze();
            analysis.MinIndex.Should().Be(1);
            analysis.MaxIndex.Should().Be(6);
            analysis.NumDistinct.Should().Be(6);
        }

        [Fact]
        public void DateAnalysisEmpty()
        {
            var analysis = Array.Empty<DateTime>().Analyze();

            analysis.MinDate.Should().BeNull();
            analysis.MaxDate.Should().BeNull();
            analysis.Total.Should().Be(0);
            analysis.NumDistinct.Should().Be(0);
        }

        [Fact]
        public void DateAnalysisSubSecondPrecision()
        {
            var d1 = new DateTime(2020, 1, 1, 10, 30, 45, 123);
            var d2 = new DateTime(2020, 1, 1, 10, 30, 45, 456);
            var analysis = new[] { d1, d2 }.Analyze();

            analysis.NumDistinct.Should().Be(2);
            analysis.Total.Should().Be(2);
            // frequency keys must not collide when dates differ only in sub-second values
            analysis.Frequency.Should().HaveCount(2);
            analysis.MinDate.Should().Be(d1);
            analysis.MaxDate.Should().Be(d2);
            analysis.MostFrequent.Should().BeNull();
        }

        [Fact]
        public void DateAnalysisAddObject()
        {
            var d1 = new DateTime(2020, 1, 1);
            var d2 = new DateTime(2020, 2, 1);
            var analyser = new DateTimeAnalyser();
            IDataAnalyser untyped = analyser;
            untyped.AddObject(d1);
            untyped.AddObject(d2);
            untyped.AddObject(d2);

            var analysis = analyser.GetMetaData().GetDateAnalysis();
            // AddObject must track min/max dates and distinct values like the typed path
            analysis.MinDate.Should().Be(d1);
            analysis.MaxDate.Should().Be(d2);
            analysis.NumDistinct.Should().Be(2);
            analysis.Total.Should().Be(3);
        }

        [Fact]
        public void NumericAnalysisSkipsNaNAndInfinity()
        {
            var analyser = new NumericAnalyser<double>();
            analyser.Add(1.0);
            analyser.Add(double.NaN);
            analyser.Add(2.0);
            analyser.Add(3.0);
            analyser.Add(double.PositiveInfinity);
            analyser.Add(double.NegativeInfinity);

            analyser.Count.Should().Be(3);
            analyser.NanCount.Should().Be(1);
            analyser.InfinityCount.Should().Be(2);
            analyser.Mean.Should().Be(2.0);
            analyser.Min.Should().Be(1.0);
            analyser.Max.Should().Be(3.0);
            analyser.SampleStdDev.Should().Be(1.0);
            analyser.Median.Should().Be(2.0);
            analyser.Mode.Should().BeNull();
        }

        [Fact]
        public void NumericAnalysisAllNaN()
        {
            var analyser = new NumericAnalyser<double>();
            analyser.Add(double.NaN);
            analyser.Add(double.NaN);

            analyser.Count.Should().Be(0);
            analyser.NanCount.Should().Be(2);
            analyser.Mean.Should().Be(0);
            analyser.Median.Should().BeNull();
            analyser.Mode.Should().BeNull();

            // writing metadata must not throw for an analysis with no finite values
            var analysis = analyser.GetMetaData().GetNumericAnalysis();
            analysis.Total.Should().Be(0);
            analysis.Median.Should().BeNull();
            analysis.Mode.Should().BeNull();
            analysis.SampleStdDev.Should().BeNull();
        }

        [Fact]
        public void NumericAnalysisAddObject()
        {
            var analyser = new NumericAnalyser<double>();
            analyser.AddObject("2.5");
            analyser.AddObject(42);
            analyser.AddObject("not a number");

            analyser.Count.Should().Be(2);
            analyser.Mean.Should().Be(22.25);
        }

        [Fact]
        public void NumericAnalysisAddObjectUsesInvariantCulture()
        {
            var original = CultureInfo.CurrentCulture;
            try {
                CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
                var analyser = new NumericAnalyser<double>();
                // "2.5" is a dot-decimal under the invariant culture, but a grouped
                // (or invalid) number under fr-FR, where the current-culture parse
                // would yield 25 or throw
                analyser.AddObject("2.5");
                analyser.Count.Should().Be(1);
                analyser.Mean.Should().Be(2.5);
            } finally {
                CultureInfo.CurrentCulture = original;
            }
        }

        [Fact]
        public void NumericModeRequiresRepeat()
        {
            var analyser = new NumericAnalyser<double>();
            analyser.Add(1);
            analyser.Add(2);
            analyser.Add(3);

            // single occurrences do not establish a mode
            analyser.Mode.Should().BeNull();

            analyser.Add(2);
            analyser.Mode.Should().Be(2);
        }

        [Fact]
        public void NumericAnalysisSingleElementNulls()
        {
            var analyser = new NumericAnalyser<double>();
            analyser.Add(5.0);

            var analysis = analyser.GetMetaData().GetNumericAnalysis();

            // sample statistics require more than one value, and must read back as null
            analysis.SampleStdDev.Should().BeNull();
            analysis.SampleVariance.Should().BeNull();
            analysis.PopulationStdDev.Should().Be(0);
            analysis.Mean.Should().Be(5);
            analysis.Median.Should().Be(5);
            analysis.Mode.Should().BeNull();
            analysis.Total.Should().Be(1);
        }

        [Fact]
        public void GetNullableValueReturnsTrueNulls()
        {
            var metaData = new MetaData();
            metaData.Set("TestUint", 7u);
            metaData.Set("TestDate", new DateTime(2020, 1, 1));

            metaData.GetNullableValue<uint>("TestUint").Should().Be(7u);
            metaData.GetNullableValue<uint>("Missing").Should().BeNull();
            metaData.GetNullableValue<DateTime>("TestDate").Should().Be(new DateTime(2020, 1, 1));
            metaData.GetNullableValue<DateTime>("MissingDate").Should().BeNull();
        }

        [Fact]
        public void StringAnalysisEmpty()
        {
            var analysis = Array.Empty<string>().Analyze();

            analysis.MinLength.Should().BeNull();
            analysis.MaxLength.Should().BeNull();
            analysis.Total.Should().Be(0);
            analysis.NumDistinct.Should().Be(0);
        }

        [Fact]
        public void StringAnalysisWithEmptyString()
        {
            var analysis = new[] { "", "abc", "" }.Analyze();

            analysis.MinLength.Should().Be(0);
            analysis.MaxLength.Should().Be(3);
            analysis.Total.Should().Be(3);
        }

        [Fact]
        public void StringAnalysisOnlyEmptyStrings()
        {
            var analysis = new[] { "", "" }.Analyze();

            // a longest length of zero must still be written, not treated as "nothing observed"
            analysis.MinLength.Should().Be(0);
            analysis.MaxLength.Should().Be(0);
        }

        [Fact]
        public void IndexAnalysisFrequencies()
        {
            var analysis = new IHaveIndices[] {
                IndexList.Create(1, 1, 2),
                IndexList.Create(2, 3),
            }.Analyze();

            // frequencies are proportions of all five observed indices
            analysis.Frequency.Should().HaveCount(3);
            analysis.Frequency.Single(f => f.Label == "1").value.Should().BeApproximately(2.0 / 5.0, 1e-9);
            analysis.Frequency.Single(f => f.Label == "2").value.Should().BeApproximately(2.0 / 5.0, 1e-9);
            analysis.Frequency.Single(f => f.Label == "3").value.Should().BeApproximately(1.0 / 5.0, 1e-9);
            analysis.MinIndex.Should().Be(1);
            analysis.MaxIndex.Should().Be(3);
            analysis.NumDistinct.Should().Be(3);
        }

        [Fact]
        public void IndexAnalysisZeroIndices()
        {
            var analysis = new IHaveIndices[] {
                IndexList.Create(0, 0),
            }.Analyze();

            // index zero is valid and must not be confused with the "nothing observed" sentinel
            analysis.MinIndex.Should().Be(0);
            analysis.MaxIndex.Should().Be(0);
            analysis.NumDistinct.Should().Be(1);
        }

        [Fact]
        public void IndexAnalysisEmpty()
        {
            var analysis = Array.Empty<IHaveIndices>().Analyze();

            analysis.MinIndex.Should().BeNull();
            analysis.MaxIndex.Should().BeNull();
            analysis.NumDistinct.Should().Be(0);
            analysis.Frequency.Should().BeEmpty();
        }

        [Fact]
        public void DimensionAnalysisMatrix()
        {
            using var context = new BrightDataContext();
            var matrix = context.CreateReadOnlyMatrix(4, 5, 0f);
            var analysis = new IReadOnlyTensor<float>[] { matrix }.Analyze();

            analysis.XDimension.Should().Be(5);
            analysis.YDimension.Should().Be(4);
            analysis.ZDimension.Should().BeNull();
            analysis.NumDistinct.Should().Be(1);
            analysis.Size.Should().Be(20);
        }

        [Fact]
        public void DimensionAnalysisDistinctShapes()
        {
            using var context = new BrightDataContext();
            var m1 = context.CreateReadOnlyMatrix(4, 5, 0f);
            var m2 = context.CreateReadOnlyMatrix(4, 5, 0f);
            var m3 = context.CreateReadOnlyMatrix(6, 2, 0f);
            var analysis = new IReadOnlyTensor<float>[] { m1, m2, m3 }.Analyze();

            // two distinct shapes observed, even though only some exceeded the running maxima
            analysis.NumDistinct.Should().Be(2);
            analysis.XDimension.Should().Be(5);
            analysis.YDimension.Should().Be(6);
        }

        [Fact]
        public void DimensionAnalysisTensor3D()
        {
            using var context = new BrightDataContext();
            var matrix = context.CreateReadOnlyMatrix(4, 5, 0f);
            var tensor = context.CreateReadOnlyTensor3D(matrix, matrix, matrix);
            var analysis = new IReadOnlyTensor<float>[] { tensor }.Analyze();

            analysis.XDimension.Should().Be(5);
            analysis.YDimension.Should().Be(4);
            analysis.ZDimension.Should().Be(3);
            analysis.Size.Should().Be(60);
        }

        [Fact]
        public void DimensionAnalysisTensor4D()
        {
            using var context = new BrightDataContext();
            var matrix = context.CreateReadOnlyMatrix(4, 5, 0f);
            var t3d1 = context.CreateReadOnlyTensor3D(matrix, matrix);
            var t3d2 = context.CreateReadOnlyTensor3D(matrix, matrix);
            var t4d = context.CreateReadOnlyTensor4D(t3d1, t3d2);

            var analyser = new DimensionAnalyser();
            analyser.Add(t4d);
            var metaData = analyser.GetMetaData();

            // the C dimension is the count of 3D tensors, not the column count
            metaData.GetNullableValue<uint>(Consts.CDimension).Should().Be(2);
            metaData.GetNullableValue<uint>(Consts.ZDimension).Should().Be(2);
            metaData.GetNullableValue<uint>(Consts.XDimension).Should().Be(5);
            metaData.GetNullableValue<uint>(Consts.YDimension).Should().Be(4);
        }

        [Fact]
        public void NormalisationFeatureScaleRoundTrip()
        {
            var analyser = new NumericAnalyser<double>();
            foreach (var v in new[] { 1.0, 2.0, 3.0, 4.0 })
                analyser.Add(v);

            var model = new NormalisationModel(NormalizationType.FeatureScale, analyser.GetMetaData());
            model.Normalize(1).Should().Be(0);
            model.Normalize(4).Should().Be(1);
            model.Normalize(2.5).Should().Be(0.5);

            var stored = new MetaData();
            model.WriteTo(stored);
            var loaded = stored.GetNormalization();

            loaded.NormalizationType.Should().Be(NormalizationType.FeatureScale);
            loaded.Divide.Should().Be(3);
            loaded.Subtract.Should().Be(1);
            loaded.Normalize(2.5).Should().Be(0.5);
            loaded.ReverseNormalize(0.5).Should().Be(2.5);
        }

        [Fact]
        public void NormalisationZeroDivideSurvivesRoundTrip()
        {
            // constant column: the FeatureScale divide is max - min = 0
            var analyser = new NumericAnalyser<double>();
            analyser.Add(5.0);
            analyser.Add(5.0);
            analyser.Add(5.0);

            var model = new NormalisationModel(NormalizationType.FeatureScale, analyser.GetMetaData());
            var stored = new MetaData();
            model.WriteTo(stored);
            var loaded = stored.GetNormalization();

            loaded.Divide.Should().Be(0);
            // a loaded model must keep the divide-by-zero guard, not produce NaN
            loaded.Normalize(5).Should().Be(0);
            double.IsNaN(loaded.Normalize(7)).Should().BeFalse();
            loaded.ReverseNormalize(0).Should().Be(5);
        }

        [Fact]
        public void NormalisationStandardZeroStdDevRoundTrip()
        {
            var analyser = new NumericAnalyser<double>();
            analyser.Add(3.0);
            analyser.Add(3.0);
            analyser.Add(3.0);
            analyser.Add(3.0);

            var model = new NormalisationModel(NormalizationType.Standard, analyser.GetMetaData());
            var stored = new MetaData();
            model.WriteTo(stored);
            var loaded = stored.GetNormalization();

            loaded.Divide.Should().Be(0);
            loaded.Subtract.Should().Be(3);
            loaded.Normalize(3).Should().Be(0);
            loaded.Normalize(10).Should().Be(7);
        }

        [Fact]
        public void FrequencyModeRequiresRepeat()
        {
            var analyser = new FrequencyAnalyser<string>();
            analyser.Add("a");
            analyser.Add("b");

            analyser.MostFrequent.Should().BeNull();

            analyser.Add("b");
            analyser.MostFrequent.Should().Be("b");
        }

        [Fact]
        public void BinnedDegenerateConfigurations()
        {
            // a zero-width range must not produce a zero step
            var sameRange = new LinearBinnedFrequencyAnalysis<double>(5, 5, 10);
            sameRange.Add(5);
            sameRange.Add(4);
            sameRange.Add(6);
            sameRange.Add(double.NaN);

            // zero bins must not be indexed
            var noBins = new LinearBinnedFrequencyAnalysis<double>(0, 10, 0);
            noBins.Add(5);
            noBins.ContinuousFrequency.Should().BeEmpty();
        }

        [Fact]
        public void BinnedTruncatesNotRounds()
        {
            var binned = new LinearBinnedFrequencyAnalysis<double>(0, 10, 10);
            binned.Add(2.6);    // belongs to bin [2,3); rounding would place it in bin 3
            binned.Add(9.9);    // bin 9
            binned.Add(10);     // exactly max: clamped into the last bin

            var bins = binned.ContinuousFrequency.ToArray();
            bins.Should().HaveCount(10);
            bins[2].Count.Should().Be(1);
            bins[3].Count.Should().Be(0);
            bins[9].Count.Should().Be(2);
        }

        [Fact]
        public void DictionaryValuesSparseIndices()
        {
            var metaData = new MetaData();
            metaData.Set(Consts.CategoryPrefix + "0", "zero");
            metaData.Set(Consts.CategoryPrefix + "2", "two");

            var values = metaData.GetDictionaryValues();

            values.GetValue(0).Should().Be("zero");
            values.GetValue(2).Should().Be("two");
            var act = () => values.GetValue(1);
            act.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void DictionaryValuesDenseIndices()
        {
            var metaData = new MetaData();
            metaData.Set(Consts.CategoryPrefix + "0", "a");
            metaData.Set(Consts.CategoryPrefix + "1", "b");
            metaData.Set(Consts.CategoryPrefix + "2", "c");

            var values = metaData.GetDictionaryValues();

            values.GetValue(0).Should().Be("a");
            values.GetValue(1).Should().Be("b");
            values.GetValue(2).Should().Be("c");
        }

        [Fact]
        public void ConvertToDoubleAddObjectIgnoresWrongTypes()
        {
            var analyser = new ConvertToDoubleNumericAnalysis<int>();
            analyser.AddObject(5);
            analyser.AddObject("wrong type");
            analyser.AddObject(null!);

            analyser.Count.Should().Be(1);
            analyser.Mean.Should().Be(5);
        }

        [Fact]
        public void SimpleNumericAnalysisFiniteValues()
        {
            var buffer = 8U.CreateInMemoryBuffer<double>(32);
            var analysis = new SimpleNumericAnalysis<double>(buffer);

            analysis.HasFiniteValues.Should().BeFalse();

            analysis.Append(new[] { double.NaN, double.PositiveInfinity }.AsSpan());
            analysis.HasFiniteValues.Should().BeFalse();
            analysis.NanCount.Should().Be(1);
            analysis.InfinityCount.Should().Be(1);

            analysis.Append(new[] { 1.5, 2.5 }.AsSpan());
            analysis.HasFiniteValues.Should().BeTrue();
            analysis.MinValue.Should().Be(1.5);
            analysis.MaxValue.Should().Be(2.5);
        }

        [Fact]
        public void MaxMetaDataWriteCountAliasesMaxWriteCount()
        {
            Consts.MaxMetaDataWriteCount.Should().Be(Consts.MaxWriteCount);
        }
    }
}
