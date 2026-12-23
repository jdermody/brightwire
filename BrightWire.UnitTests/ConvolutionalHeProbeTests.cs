using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AwesomeAssertions;
using BrightData;
using BrightData.Cuda;
using BrightData.LinearAlgebra;
using BrightData.UnitTests.Helper;
using BrightWire.ExecutionGraph;
using BrightWire.TrainingData.Helper;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// Probe: replicates the MNISTTensorTrainer convolutional network (He init, Adam 0.001)
    /// on synthetic 28x28 data and asserts no epoch reports NaN.
    /// </summary>
    public class ConvolutionalHeProbeTests : CpuBase
    {
        sealed class Collector : INotifyOperationProgress
        {
            public List<string> Messages { get; } = [];
            public void OnStartOperation(Guid operationId, string? msg = null) { }
            public void OnOperationProgress(Guid operationId, float progress) { }
            public void OnCompleteOperation(Guid operationId, bool wasCancelled) { }
            public void OnMessage(string msg) => Messages.Add(msg);
        }

        internal async Task TrainAndCollect(BrightDataContext context, bool cuda, bool useHe = true, bool zeroBias = false)
        {
            if (cuda)
                context.UseCuda();
            var collector = new Collector();
            context.UserNotifications = collector;

            var builder = context.Create3DTensorToVectorTableBuilder();
            var random = new Random(42);
            for (var sample = 0; sample < 128; sample++) {
                var rows = new IReadOnlyVector<float>[28];
                for (var y = 0; y < 28; y++) {
                    var row = new float[28];
                    for (var x = 0; x < 28; x++)
                        row[x] = random.NextDouble() < 0.12 ? (float)random.NextDouble() : 0f;
                    rows[y] = context.CreateReadOnlyVector(row);
                }
                var tensor = context.CreateReadOnlyTensor3D(context.CreateReadOnlyMatrixFromRows(rows));
                var label = random.Next(10);
                builder.AddRow(tensor, context.CreateReadOnlyVector(10, i => i == label ? 1f : 0f));
            }
            var table = await builder.BuildInMemory();

            var graph = context.CreateGraphFactory();
            var trainingData = await graph.CreateDataSource(table);
            graph.CurrentPropertySet
                .Use(graph.GradientDescent.Adam);
            if (useHe)
                graph.CurrentPropertySet.Use(graph.HeWeightInitialisation(normal: true, leak: 0.01f, zeroBias: zeroBias));
            else
                graph.CurrentPropertySet.Use(graph.GaussianWeightInitialisation(false, 0.1f, GaussianVarianceCalibration.SquareRoot2N));

            var engine = graph.CreateTrainingEngine(trainingData,
                graph.ErrorMetric.CreateCategoricalCrossEntropy(10), 0.001f, 32);
            graph.Connect(engine)
                .AddConvolutional(filterCount: 16, padding: 2, filterWidth: 5, filterHeight: 5, xStride: 1, yStride: 1, shouldBackpropagate: false)
                .Add(graph.LeakyReluActivation())
                .AddMaxPooling(filterWidth: 2, filterHeight: 2, xStride: 2, yStride: 2)
                .AddConvolutional(filterCount: 32, padding: 2, filterWidth: 5, filterHeight: 5, xStride: 1, yStride: 1)
                .Add(graph.LeakyReluActivation())
                .AddMaxPooling(filterWidth: 2, filterHeight: 2, xStride: 2, yStride: 2)
                .TransposeFrom4DTensorToMatrix()
                .AddFeedForward(256)
                .Add(graph.LeakyReluActivation())
                .AddFeedForward(10)
                .Add(graph.SoftMaxActivation())
                .AddBackpropagation();

            await engine.Train(3, trainingData.CloneWith(table), _ => { });
            foreach (var message in collector.Messages)
                Console.WriteLine(message);
            collector.Messages.Should().NotContain(m => m.Contains("NaN", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public Task CpuHeZeroBiasConvolutionalDoesNotDegenerate() => TrainAndCollect(_context, false, useHe: true, zeroBias: true);

        [Fact]
        public Task CpuGaussianConvolutionalDoesNotDegenerate() => TrainAndCollect(_context, false, useHe: false);

        [Fact]
        public Task CpuHeConvolutionalDoesNotDegenerate() => TrainAndCollect(_context, false);
    }

    public class ConvolutionalHeCudaProbeTests : CudaBase
    {
        [Fact]
        public Task CudaHeConvolutionalDoesNotDegenerate() => new ConvolutionalHeProbeTests().TrainAndCollect(_context, true);
    }
}
