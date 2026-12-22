using System.Collections.Generic;
using BrightData.UnitTests.Helper;
using BrightWire.Models;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    public class ModelTests : UnitTestBase
    {
        [Fact]
        public void TestVisitNodesResolvesWiresToInputNode()
        {
            var input = new ExecutionGraphModel.Node { Id = "input" };
            var other = new ExecutionGraphModel.Node { Id = "other" };
            var model = new ExecutionGraphModel
            {
                InputNode = input,
                OtherNodes = [other],
                // include a wire that cycles back into the input node
                Wires = [new("input", "other", 0), new("other", "input", 1)]
            };
            var visited = new List<string>();
            model.VisitNodes(0, (param, node, channel) => visited.Add(node.Id), (param, node) => { });
            // each node is visited exactly once - the wire back into the input resolves to
            // the root instance so the reference based cycle detection holds
            visited.Should().Equal("input", "other");
        }

        [Fact]
        public void TestConfusionMatrixReflectsLabelReassignment()
        {
            var matrix = new ConfusionMatrix
            {
                ClassificationLabels = ["cat", "dog"],
                Classifications =
                [
                    new ConfusionMatrix.ExpectedClassification
                    {
                        ClassificationIndex = 0,
                        ActualClassifications = [new ConfusionMatrix.ActualClassification { ClassificationIndex = 1, Count = 5 }]
                    }
                ]
            };
            matrix.GetCount("cat", "dog").Should().Be(5);

            // reassigning the labels must invalidate any cached lookup
            matrix.ClassificationLabels = ["feline", "canine"];
            matrix.GetCount("cat", "dog").Should().Be(0);
            matrix.GetCount("feline", "canine").Should().Be(5);
        }

        [Fact]
        public void TestConfusionMatrixHandlesDuplicateLabels()
        {
            var matrix = new ConfusionMatrix
            {
                ClassificationLabels = ["cat", "cat", "dog"],
                Classifications =
                [
                    new ConfusionMatrix.ExpectedClassification
                    {
                        ClassificationIndex = 0,
                        ActualClassifications = [new ConfusionMatrix.ActualClassification { ClassificationIndex = 2, Count = 3 }]
                    }
                ]
            };
            // the first index wins for a duplicated label rather than throwing
            matrix.GetCount("cat", "dog").Should().Be(3);
        }

        [Fact]
        public void TestConfusionMatrixAsXmlIsFlushed()
        {
            var matrix = new ConfusionMatrix
            {
                ClassificationLabels = ["cat", "dog"],
                Classifications =
                [
                    new ConfusionMatrix.ExpectedClassification
                    {
                        ClassificationIndex = 0,
                        ActualClassifications = [new ConfusionMatrix.ActualClassification { ClassificationIndex = 1, Count = 5 }]
                    }
                ]
            };

            // regression - the xml writer must be flushed before the string builder is read,
            // otherwise the buffered xml is lost and an empty string is returned
            var xml = matrix.AsXml;
            xml.Should().Contain("<confusion-matrix>");
            xml.Should().Contain("expected-classification");
            xml.Should().Contain("count=\"5\"");
        }
    }
}