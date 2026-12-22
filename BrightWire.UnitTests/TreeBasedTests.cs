using System;
using System.Linq;
using System.Threading.Tasks;
using BrightData;
using BrightData.UnitTests.Helper;
using BrightWire.TrainingData.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    public class TreeBasedTests : CpuBase
    {
        /// <summary>
        /// Builds a small table with a numeric feature (height), a categorical feature (colour) and a
        /// string target (fruit). Both features perfectly separate the two classes, so any split on
        /// either of them is fully informative - this keeps the assertions deterministic
        /// </summary>
        async Task<IDataTable> CreateFruitTable()
        {
            var builder = _context.CreateTableBuilder();
            builder.CreateColumn(BrightDataType.Float, "height");
            builder.CreateColumn(BrightDataType.String, "colour");
            builder.CreateColumn(BrightDataType.String, "fruit").MetaData.SetTarget(true);

            builder.AddRow(1.0f, "red", "apple");
            builder.AddRow(1.5f, "red", "apple");
            builder.AddRow(2.0f, "red", "apple");
            builder.AddRow(2.5f, "red", "apple");
            builder.AddRow(3.0f, "red", "apple");
            builder.AddRow(3.5f, "red", "apple");
            builder.AddRow(4.5f, "green", "orange");
            builder.AddRow(5.0f, "green", "orange");
            builder.AddRow(5.5f, "green", "orange");
            builder.AddRow(6.0f, "green", "orange");
            builder.AddRow(6.5f, "green", "orange");
            builder.AddRow(7.0f, "green", "orange");
            return await builder.BuildInMemory();
        }

        [Fact]
        public async Task TestDecisionTree()
        {
            var data = await CreateFruitTable();
            var model = data.TrainDecisionTree();

            // the features must actually be used - a degenerate single node tree would mean they
            // were silently ignored and the model is nothing more than a majority class stub
            model.Root.Children.Should().NotBeNull();
            model.Root.Children!.Should().HaveCount(2);

            var classifier = model.CreateClassifier();
            var targetColumn = data.GetTargetColumnOrThrow();
            var rows = await data.GetRows();
            // with both features perfectly separating the classes every training row must be classified correctly
            foreach (var row in rows) {
                classifier.Classify(row).GetBestClassification().Should().Be(row.Get<string>(targetColumn));
            }

            // regression - the buffered xml must be flushed before the string builder is read
            var xml = model.AsXml;
            xml.Should().Contain("<node");
            xml.Should().Contain("classification=");
            xml.Should().Contain("matches=");
        }

        [Fact]
        public async Task TestRandomForest()
        {
            var data = await CreateFruitTable();
            var model = await data.TrainRandomForest();
            var classifier = model.CreateClassifier();
            var rows = await data.GetRows();

            // every possible tree split of this data set classifies these rows correctly,
            // so the forest vote is deterministic
            classifier.Classify(rows[0]).GetBestClassification().Should().Be("apple");
            classifier.Classify(rows[11]).GetBestClassification().Should().Be("orange");
        }

        [Fact]
        public async Task TestTrainWithoutUsableFeatureColumnsThrows()
        {
            // a table whose only feature is an index list has no categorical or numeric columns -
            // training must fail loudly rather than silently producing a majority class stub
            var stringTableBuilder = new StringTableBuilder();
            var data = await NaiveBayesTests.GetSimpleChineseSet(_context, stringTableBuilder)
                .ConvertToWeightedIndexList(false).AsSpan()
                .ConvertToTable(_context)
            ;
            var act = () => data.TrainDecisionTree();
            act.Should().Throw<ArgumentException>();
        }
    }
}
