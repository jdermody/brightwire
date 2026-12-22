using System.Linq;
using System.Threading.Tasks;
using BrightData;
using BrightData.Types;
using BrightData.UnitTests.Helper;
using BrightWire.Models.Bayesian;
using BrightWire.TrainingData.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    public class NaiveBayesTests : CpuBase
    {
        [Fact]
        public async Task TestNaiveBayes()
        {
            var dataTable = _context.CreateTableBuilder();
            dataTable.CreateColumn(BrightDataType.Float, "height");
            dataTable.CreateColumn(BrightDataType.Int, "weight");
            dataTable.CreateColumn(BrightDataType.Int, "foot-size");
            dataTable.CreateColumn(BrightDataType.String, "gender").MetaData.SetTarget(true);

            // sample data from: https://en.wikipedia.org/wiki/Naive_Bayes_classifier
            dataTable.AddRow(6f, 180, 12, "male");
            dataTable.AddRow(5.92f, 190, 11, "male");
            dataTable.AddRow(5.58f, 170, 12, "male");
            dataTable.AddRow(5.92f, 165, 10, "male");
            dataTable.AddRow(5f, 100, 6, "female");
            dataTable.AddRow(5.5f, 150, 8, "female");
            dataTable.AddRow(5.42f, 130, 7, "female");
            dataTable.AddRow(5.75f, 150, 9, "female");
            var index = await dataTable.BuildInMemory();

            var testData = _context.CreateTableBuilder();
            testData.CreateColumnsFrom(index);
            testData.AddRow(6f, 130, 8, "?");
            var testDataTable = await testData.BuildInMemory();

            var model = await index.TrainNaiveBayes();
            var classifier = model.CreateClassifier();
            var row = await testDataTable[0];
            var classification = classifier.Classify(row);
            classification.First().Label.Should().Be("female");
        }

        public static IndexListWithLabel<string>[] GetSimpleChineseSet(BrightDataContext context, StringTableBuilder stringTableBuilder)
        {
            // sample data from: http://nlp.stanford.edu/IR-book/html/htmledition/naive-bayes-text-classification-1.html
            var data = new[] {
                (["Chinese", "Beijing", "Chinese"], true),
                (["Chinese", "Chinese", "Shanghai"], true),
                (["Chinese", "Macao"], true),
                (new[] { "Tokyo", "Japan", "Chinese" }, false),
            };

            return [.. data.Select(r => new IndexListWithLabel<string>(r.Item2 ? "china" : "japan", IndexList.Create(r.Item1.Select(stringTableBuilder.GetIndex))))];
        }

        static readonly string[] _stringTable = ["Chinese", "Chinese", "Chinese", "Tokyo", "Japan" ];
        public static IndexList GetTestRow(BrightDataContext context, StringTableBuilder stringTableBuilder)
        {
            return IndexList.Create(_stringTable.Select(stringTableBuilder.GetIndex));
        }

        [Fact]
        public void TestMultinomialNaiveBayes()
        {
            var stringTableBuilder = new StringTableBuilder();
            var data = GetSimpleChineseSet(_context, stringTableBuilder);
            var model = data.TrainMultinomialNaiveBayes();
            var classifier = model.CreateClassifier();
            var classification = classifier.Classify(GetTestRow(_context, stringTableBuilder));
            classification.MaxBy(c => c.Weight).Label.Should().Be("china");
        }

        [Fact]
        public void TestBernoulliNaiveBayes()
        {
            var stringTableBuilder = new StringTableBuilder();
            var data = GetSimpleChineseSet(_context, stringTableBuilder);
            var model = data.TrainBernoulliNaiveBayes();
            var classifier = model.CreateClassifier();
            var classification = classifier.Classify(GetTestRow(_context, stringTableBuilder));
            classification.MaxBy(c => c.Weight).Label.Should().Be("japan");
        }

        [Fact]
        public async Task TestNaiveBayesCategoricalFeatures()
        {
            // class "a" always shows "x" and class "b" never does. Before the fix, an unseen category
            // received a log probability of zero (probability one), which inverted the classification
            var dataTable = _context.CreateTableBuilder();
            dataTable.CreateColumn(BrightDataType.String, "colour");
            dataTable.CreateColumn(BrightDataType.String, "class").MetaData.SetTarget(true);
            dataTable.AddRow("x", "a");
            dataTable.AddRow("x", "a");
            dataTable.AddRow("x", "a");
            dataTable.AddRow("y", "b");
            dataTable.AddRow("y", "b");
            var index = await dataTable.BuildInMemory();

            var model = await index.TrainNaiveBayes();

            model.Class.Length.Should().Be(2);
            foreach (var cls in model.Class) {
                var column = cls.ColumnSummary.Single(c => c.Type == NaiveBayes.ColumnType.Categorical);
                // Laplace smoothing over the global vocabulary means probabilities sum to one
                // and every category is represented in every class
                column.Probability.Select(p => p.Category).Should().BeEquivalentTo(new[] { "x", "y" });
                column.Probability.Sum(p => p.Probability).Should().BeApproximately(1.0, 1e-12);
            }

            var testData = _context.CreateTableBuilder();
            testData.CreateColumnsFrom(index);
            testData.AddRow("x", "?");
            var testDataTable = await testData.BuildInMemory();
            var row = await testDataTable[0];
            var classification = model.CreateClassifier().Classify(row);
            classification.First().Label.Should().Be("a");
        }

        [Fact]
        public async Task TestNaiveBayesZeroVarianceColumn()
        {
            // the "const" class has a constant height, giving a zero sample variance.
            // Before the fix, the Gaussian density divided by zero and produced NaN scores
            var dataTable = _context.CreateTableBuilder();
            dataTable.CreateColumn(BrightDataType.Float, "height");
            dataTable.CreateColumn(BrightDataType.String, "class").MetaData.SetTarget(true);
            dataTable.AddRow(5.0f, "const");
            dataTable.AddRow(5.0f, "const");
            dataTable.AddRow(5.0f, "const");
            dataTable.AddRow(1.0f, "vary");
            dataTable.AddRow(5.0f, "vary");
            dataTable.AddRow(9.0f, "vary");
            var index = await dataTable.BuildInMemory();

            var model = await index.TrainNaiveBayes();

            model.Class.Single(c => c.Label == "const")
                .ColumnSummary.Single(col => col.Type == NaiveBayes.ColumnType.ContinuousGaussian)
                .Variance.Should().Be(0);

            var testData = _context.CreateTableBuilder();
            testData.CreateColumnsFrom(index);
            testData.AddRow(5.0f, "?");
            var testDataTable = await testData.BuildInMemory();
            var row = await testDataTable[0];
            // the variance floor keeps the density finite, so the constant class wins decisively
            model.CreateClassifier().Classify(row).First().Label.Should().Be("const");
        }

        [Fact]
        public async Task TestNaiveBayesSingleSampleClassUsesPooledVariance()
        {
            // Before the fix, a class with a single sample had its numeric columns silently dropped
            // because SampleVariance is null, so classes were scored over different column sets
            var dataTable = _context.CreateTableBuilder();
            dataTable.CreateColumn(BrightDataType.Float, "height");
            dataTable.CreateColumn(BrightDataType.String, "class").MetaData.SetTarget(true);
            dataTable.AddRow(6.0f, "single");
            dataTable.AddRow(5.0f, "many");
            dataTable.AddRow(5.5f, "many");
            dataTable.AddRow(6.5f, "many");
            dataTable.AddRow(7.0f, "many");
            var index = await dataTable.BuildInMemory();

            var model = await index.TrainNaiveBayes();

            // all classes are modelled over the same set of columns
            var expectedColumns = model.Class[0].ColumnSummary.Select(c => c.ColumnIndex).OrderBy(i => i).ToArray();
            foreach (var cls in model.Class)
                cls.ColumnSummary.Select(c => c.ColumnIndex).OrderBy(i => i).Should().Equal(expectedColumns);

            // the single sample class falls back to the pooled variance
            model.Class.Single(c => c.Label == "single").ColumnSummary.Single()
                .Variance.Should().BeGreaterThan(0);
        }
    }
}
