using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using BrightData;
using BrightData.Helper;
using BrightData.Types;
using BrightData.UnitTests.Helper;
using BrightWire.Models.Bayesian;
using BrightWire.TrainingData.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    public class BayesianModelSerializationTests : CpuBase
    {
        static T RoundTrip<T>(BrightDataContext context, T model) where T : IAmSerializable
        {
            var bytes = model.GetData();
            using var stream = new MemoryStream(bytes);
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            return context.Create<T>(reader);
        }

        [Fact]
        public async Task TestNaiveBayesSerializationRoundTrip()
        {
            var dataTable = _context.CreateTableBuilder();
            dataTable.CreateColumn(BrightDataType.Float, "height");
            dataTable.CreateColumn(BrightDataType.String, "colour");
            dataTable.CreateColumn(BrightDataType.String, "gender").MetaData.SetTarget(true);
            dataTable.AddRow(6.0f, "red", "male");
            dataTable.AddRow(5.9f, "red", "male");
            dataTable.AddRow(5.5f, "blue", "female");
            dataTable.AddRow(5.0f, "blue", "female");
            var index = await dataTable.BuildInMemory();

            var model = await index.TrainNaiveBayes();
            var restored = RoundTrip(_context, model);

            restored.Class.Length.Should().Be(model.Class.Length);
            for (var i = 0; i < model.Class.Length; i++) {
                restored.Class[i].Label.Should().Be(model.Class[i].Label);
                restored.Class[i].Prior.Should().Be(model.Class[i].Prior);
                restored.Class[i].LogPrior.Should().Be(model.Class[i].LogPrior);
                restored.Class[i].ColumnSummary.Length.Should().Be(model.Class[i].ColumnSummary.Length);
            }

            // classification behaviour survives the round trip
            var testData = _context.CreateTableBuilder();
            testData.CreateColumnsFrom(index);
            testData.AddRow(6.0f, "red", "?");
            var testDataTable = await testData.BuildInMemory();
            var row = await testDataTable[0];
            model.CreateClassifier().Classify(row).First().Label.Should().Be("male");
            restored.CreateClassifier().Classify(row).First().Label.Should().Be("male");
        }

        [Fact]
        public void TestBernoulliNaiveBayesSerializationRoundTrip()
        {
            var stringTableBuilder = new StringTableBuilder();
            var data = NaiveBayesTests.GetSimpleChineseSet(_context, stringTableBuilder);
            var model = data.TrainBernoulliNaiveBayes();
            var restored = RoundTrip(_context, model);

            restored.Vocabulary.Should().Equal(model.Vocabulary);
            restored.ClassData.Length.Should().Be(model.ClassData.Length);
            foreach (var (original, copy) in model.ClassData.Zip(restored.ClassData)) {
                copy.Label.Should().Be(original.Label);
                copy.Prior.Should().Be(original.Prior);
                copy.MissingProbability.Should().Be(original.MissingProbability);
                copy.InverseMissingProbability.Should().Be(original.InverseMissingProbability);
                copy.Index.Length.Should().Be(original.Index.Length);
                for (var i = 0; i < original.Index.Length; i++) {
                    copy.Index[i].StringIndex.Should().Be(original.Index[i].StringIndex);
                    copy.Index[i].ConditionalProbability.Should().Be(original.Index[i].ConditionalProbability);
                    copy.Index[i].InverseProbability.Should().Be(original.Index[i].InverseProbability);
                }
            }

            var testRow = NaiveBayesTests.GetTestRow(_context, stringTableBuilder);
            model.CreateClassifier().Classify(testRow).First().Label.Should().Be("japan");
            restored.CreateClassifier().Classify(testRow).First().Label.Should().Be("japan");
        }

        [Fact]
        public void TestMultinomialNaiveBayesSerializationRoundTrip()
        {
            var stringTableBuilder = new StringTableBuilder();
            var data = NaiveBayesTests.GetSimpleChineseSet(_context, stringTableBuilder);
            var model = data.TrainMultinomialNaiveBayes();
            var restored = RoundTrip(_context, model);

            restored.ClassData.Length.Should().Be(model.ClassData.Length);
            foreach (var (original, copy) in model.ClassData.Zip(restored.ClassData)) {
                copy.Label.Should().Be(original.Label);
                copy.Prior.Should().Be(original.Prior);
                copy.MissingProbability.Should().Be(original.MissingProbability);
                copy.Index.Length.Should().Be(original.Index.Length);
                for (var i = 0; i < original.Index.Length; i++) {
                    copy.Index[i].StringIndex.Should().Be(original.Index[i].StringIndex);
                    copy.Index[i].ConditionalProbability.Should().Be(original.Index[i].ConditionalProbability);
                }
            }

            var testRow = NaiveBayesTests.GetTestRow(_context, stringTableBuilder);
            model.CreateClassifier().Classify(testRow).First().Label.Should().Be("china");
            restored.CreateClassifier().Classify(testRow).First().Label.Should().Be("china");
        }
    }
}