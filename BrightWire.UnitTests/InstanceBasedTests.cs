using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using BrightData;
using BrightData.Helper;
using BrightData.Types;
using BrightData.UnitTests.Helper;
using BrightWire.Models.InstanceBased;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    public class InstanceBasedTests : CpuBase
    {
        [Fact]
        public async Task Knn()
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

            var model = await index.TrainKNearestNeighbours();
            var classifier = model.CreateClassifier(_context.LinearAlgebraProvider, 2);
            var row = await testDataTable[0];
            var classification = classifier.Classify(row);
            classification.MaxBy(c => c.Weight).Label.Should().Be("female");
        }

        [Fact]
        public async Task KnnWithCategoricalFeature()
        {
            var (index, testDataTable) = await BuildColourData(_context);

            var model = await index.TrainKNearestNeighbours();
            model.VectorisationMetaData!.Length.Should().Be(2);
            // one hot colour (2 categories) plus height (1)
            model.Instance[0].Length.Should().Be(3);

            var classifier = model.CreateClassifier(_context.LinearAlgebraProvider, 2);
            var row = await testDataTable[0];
            var classification = classifier.Classify(row);
            classification.MaxBy(c => c.Weight).Label.Should().Be("male");
        }

        [Fact]
        public async Task KnnSerialisationRoundTrip()
        {
            var (index, testDataTable) = await BuildColourData(_context);

            var model = await index.TrainKNearestNeighbours();

            var bytes = model.GetData();
            using var stream = new MemoryStream(bytes);
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            var restored = _context.Create<KNearestNeighbours>(reader);

            restored.Instance.Length.Should().Be(model.Instance.Length);
            restored.Classification.Should().Equal(model.Classification);
            restored.DataColumns.Should().Equal(model.DataColumns);
            restored.TargetColumn.Should().Be(model.TargetColumn);
            restored.VectorisationMetaData!.Length.Should().Be(model.VectorisationMetaData!.Length);
            for (var i = 0; i < model.Instance.Length; i++)
                restored.Instance[i].Should().Equal(model.Instance[i]);

            // the restored model must reproduce the training-time encoding, one hot categories included
            var row = await testDataTable[0];
            var expected = model.CreateClassifier(_context.LinearAlgebraProvider, 2).Classify(row);
            var actual = restored.CreateClassifier(_context.LinearAlgebraProvider, 2).Classify(row);
            actual.Select(c => c.Label).Should().Equal(expected.Select(c => c.Label));
            actual.MaxBy(c => c.Weight).Label.Should().Be("male");
        }

        [Fact]
        public async Task KnnReadsLegacyStreamWithoutVectorisationMetaData()
        {
            var (index, testDataTable) = await BuildGenderData(_context, [6f, 130, 8, "?"]);
            var model = await index.TrainKNearestNeighbours();

            // write only the fields that existed before vectorisation metadata was
            // introduced, simulating a stream produced by the previous serialisation format
            byte[] legacyBytes;
            using (var temp = new MemoryStream()) {
                using var writer = new BinaryWriter(temp, Encoding.UTF8, true);
                model.Instance.WriteTo(writer);
                model.Classification.WriteTo(writer);
                model.DataColumns.WriteTo(writer);
                model.TargetColumn.WriteTo(writer);
                writer.Flush();
                legacyBytes = temp.ToArray();
            }

            using var stream = new MemoryStream(legacyBytes);
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            var legacy = _context.Create<KNearestNeighbours>(reader);

            legacy.VectorisationMetaData.Should().BeNull();
            legacy.Instance.Length.Should().Be(model.Instance.Length);
            legacy.Classification.Should().Equal(model.Classification);
            legacy.DataColumns.Should().Equal(model.DataColumns);
            legacy.TargetColumn.Should().Be(model.TargetColumn);

            // the classifier falls back to reading feature columns as raw floats, which
            // is consistent with training for the numeric columns in this dataset
            var row = await testDataTable[0];
            legacy.CreateClassifier(_context.LinearAlgebraProvider, 2).Classify(row).MaxBy(c => c.Weight).Label.Should().Be("female");
        }

        [Fact]
        public async Task KnnExactMatchProducesFiniteWeights()
        {
            var (index, testDataTable) = await BuildGenderData(_context, [6f, 180, 12, "?"]);

            var model = await index.TrainKNearestNeighbours();
            var classifier = model.CreateClassifier(_context.LinearAlgebraProvider, 2);
            var row = await testDataTable[0];
            var classification = classifier.Classify(row);

            classification.Should().NotBeEmpty();
            foreach (var c in classification) {
                float.IsInfinity(c.Weight).Should().BeFalse();
                float.IsNaN(c.Weight).Should().BeFalse();
            }
            classification.MaxBy(c => c.Weight).Label.Should().Be("male");
        }

        [Fact]
        public async Task KnnWithKExceedingInstanceCount()
        {
            var (index, testDataTable) = await BuildGenderData(_context, [6f, 130, 8, "?"]);

            var model = await index.TrainKNearestNeighbours();
            var classifier = model.CreateClassifier(_context.LinearAlgebraProvider, 100);
            var row = await testDataTable[0];
            var classification = classifier.Classify(row);

            classification.Select(c => c.Label).Should().BeEquivalentTo(new[] { "male", "female" });
            classification.MaxBy(c => c.Weight).Label.Should().Be("female");
        }

        [Fact]
        public async Task KnnWithManhattanDistance()
        {
            var (index, testDataTable) = await BuildGenderData(_context, [6f, 130, 8, "?"]);

            var model = await index.TrainKNearestNeighbours();
            var classifier = model.CreateClassifier(_context.LinearAlgebraProvider, 2, DistanceMetric.Manhattan);
            var row = await testDataTable[0];
            var classification = classifier.Classify(row);
            classification.MaxBy(c => c.Weight).Label.Should().Be("female");
        }

        [Fact]
        public async Task KnnClassifiesDataTable()
        {
            var (index, testDataTable) = await BuildGenderData(_context, [6f, 130, 8, "?"]);

            var model = await index.TrainKNearestNeighbours();
            var classifier = model.CreateClassifier(_context.LinearAlgebraProvider, 2);

            var count = 0;
            await foreach (var item in testDataTable.Classify(classifier)) {
                item.Classification.MaxBy(c => c.Weight).Label.Should().Be("female");
                count++;
            }
            count.Should().Be(1);
        }

        [Fact]
        public void KnnRejectsInconsistentModels()
        {
            var mismatchedCounts = new KNearestNeighbours {
                Instance = [new float[] { 1f, 2f }],
                Classification = ["a", "b", "c"],
                DataColumns = [0, 1]
            };
            Action actCounts = () => mismatchedCounts.CreateClassifier(_context.LinearAlgebraProvider, 1);
            actCounts.Should().Throw<ArgumentException>();

            var mismatchedMetadata = new KNearestNeighbours {
                Instance = [new float[] { 1f, 2f }],
                Classification = ["a"],
                DataColumns = [0, 1],
                VectorisationMetaData = [new MetaData(), new MetaData(), new MetaData()]
            };
            Action actMetadata = () => mismatchedMetadata.CreateClassifier(_context.LinearAlgebraProvider, 1);
            actMetadata.Should().Throw<ArgumentException>();

            var mismatchedFeatures = new KNearestNeighbours {
                Instance = [new float[] { 1f, 2f, 3f }],
                Classification = ["a"],
                DataColumns = [0, 1]
            };
            Action actFeatures = () => mismatchedFeatures.CreateClassifier(_context.LinearAlgebraProvider, 1);
            actFeatures.Should().Throw<ArgumentException>();
        }

        [Fact]
        public async Task KnnHandBuiltModelFallsBackToRawFloats()
        {
            var dataTable = _context.CreateTableBuilder();
            dataTable.CreateColumn(BrightDataType.Float, "x");
            dataTable.CreateColumn(BrightDataType.Float, "y");
            dataTable.CreateColumn(BrightDataType.String, "target").MetaData.SetTarget(true);
            dataTable.AddRow(1.1f, 2.1f, "?");
            dataTable.AddRow(9f, 9f, "?");
            var table = await dataTable.BuildInMemory();

            // no vectorisation metadata - the classifier reads feature columns as raw floats
            var model = new KNearestNeighbours {
                Instance = [new float[] { 1f, 2f }, new float[] { 9f, 9f }],
                Classification = ["low", "high"],
                DataColumns = [0, 1]
            };
            var classifier = model.CreateClassifier(_context.LinearAlgebraProvider, 1);

            var lowRow = await table[0];
            classifier.Classify(lowRow).MaxBy(c => c.Weight).Label.Should().Be("low");
            var highRow = await table[1];
            classifier.Classify(highRow).MaxBy(c => c.Weight).Label.Should().Be("high");
        }

        [Fact]
        public async Task KnnDisposal()
        {
            var (index, testDataTable) = await BuildGenderData(_context, [6f, 130, 8, "?"]);

            var model = await index.TrainKNearestNeighbours();
            var classifier = model.CreateClassifier(_context.LinearAlgebraProvider, 2);
            var row = await testDataTable[0];
            classifier.Classify(row).Should().NotBeEmpty();

            var disposable = (IDisposable)classifier;
            disposable.Dispose();
            disposable.Dispose(); // repeated disposal must be safe

            Action act = () => classifier.Classify(row);
            act.Should().Throw<ObjectDisposedException>();
        }

        static async Task<(IDataTable Training, IDataTable Test)> BuildGenderData(BrightDataContext context, object[] testRow)
        {
            var dataTable = context.CreateTableBuilder();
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

            var testData = context.CreateTableBuilder();
            testData.CreateColumnsFrom(index);
            testData.AddRow(testRow);
            var testDataTable = await testData.BuildInMemory();
            return (index, testDataTable);
        }

        static async Task<(IDataTable Training, IDataTable Test)> BuildColourData(BrightDataContext context)
        {
            var dataTable = context.CreateTableBuilder();
            dataTable.CreateColumn(BrightDataType.String, "colour");
            dataTable.CreateColumn(BrightDataType.Float, "height");
            dataTable.CreateColumn(BrightDataType.String, "gender").MetaData.SetTarget(true);
            dataTable.AddRow("red", 6.0f, "male");
            dataTable.AddRow("red", 5.9f, "male");
            dataTable.AddRow("blue", 5.5f, "female");
            dataTable.AddRow("blue", 5.0f, "female");
            var index = await dataTable.BuildInMemory();

            var testData = context.CreateTableBuilder();
            testData.CreateColumnsFrom(index);
            testData.AddRow("red", 6.1f, "?");
            var testDataTable = await testData.BuildInMemory();
            return (index, testDataTable);
        }
    }
}
