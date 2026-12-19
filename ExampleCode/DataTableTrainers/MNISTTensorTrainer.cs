using System;
using System.Linq;
using System.Threading.Tasks;
using BrightData;
using BrightWire;
using BrightWire.Models;

namespace ExampleCode.DataTableTrainers
{
    internal class MnistTensorTrainer(IDataTable training, IDataTable test) : DataTableTrainer(null, training, test)
    {
        public async Task<ExecutionGraphModel?> TrainConvolutionalNeuralNetwork(
            uint hiddenLayerSize = 1024,
            uint numIterations = 20,
            float trainingRate = 0.1f,
            uint batchSize = 128
        ) {
            var context = Training.Context;
            var graph = context.CreateGraphFactory();
            var trainingData = await graph.CreateDataSource(Training);
            context.LinearAlgebraProvider.BindThread();

            // the network ends with a softmax activation, so train with the categorical (softmax) cross
            // entropy loss; accuracy is still reported via the one hot encoding metric below
            var errorMetric = graph.ErrorMetric.CreateCategoricalCrossEntropy(trainingData.GetOutputSizeOrThrow());
            var accuracyMetric = graph.ErrorMetric.OneHotEncoding;

            // configure the network properties
            graph.CurrentPropertySet
                .Use(graph.GradientDescent.Adam)
                .Use(graph.GaussianWeightInitialisation(false, 0.1f, GaussianVarianceCalibration.SquareRoot2N))
            ;

            // create the network
            var engine = graph.CreateTrainingEngine(trainingData, errorMetric, trainingRate, batchSize);
            //if (!String.IsNullOrWhiteSpace(outputModelPath) && File.Exists(outputModelPath)) {
            //    Console.WriteLine("Loading existing model from: " + outputModelPath);
                //using (var file = new FileStream(outputModelPath, FileMode.Open, FileAccess.Read)) {
                //    var model = Serializer.Deserialize<GraphModel>(file);
                //    engine = graph.CreateTrainingEngine(trainingData, model.Graph, LEARNING_RATE, BATCH_SIZE);
                //}
            //} else {
                graph.Connect(engine)
                 .AddConvolutional(filterCount: 16, padding: 2, filterWidth: 5, filterHeight: 5, xStride: 1, yStride: 1, shouldBackpropagate: false)
                 .Add(graph.LeakyReluActivation())
                 .AddMaxPooling(filterWidth: 2, filterHeight: 2, xStride: 2, yStride: 2)
                 .AddConvolutional(filterCount: 32, padding: 2, filterWidth: 5, filterHeight: 5, xStride: 1, yStride: 1)
                 .Add(graph.LeakyReluActivation())
                 .AddMaxPooling(filterWidth: 2, filterHeight: 2, xStride: 2, yStride: 2)
                 .TransposeFrom4DTensorToMatrix()
                 .AddFeedForward(hiddenLayerSize)
                 .Add(graph.LeakyReluActivation())
                 //.AddDropOut(dropOutPercentage: 0.5f)
                 .AddFeedForward(trainingData.GetOutputSizeOrThrow())
                 .Add(graph.SoftMaxActivation())
                 .AddBackpropagation()
                ;
            //}

            // lower the learning rate over time
            engine.LearningContext.ScheduleLearningRate(Convert.ToUInt32(numIterations * 0.75), trainingRate / 2);

            // train the network for twenty iterations, saving the model on each improvement
            ExecutionGraphModel? bestGraph = null;
            var testData = trainingData.CloneWith(Test);
            await engine.Train(numIterations, testData, model => {
                bestGraph = model.Graph;
                //if (!String.IsNullOrWhiteSpace(outputModelPath)) {
                //    using (var file = new FileStream(outputModelPath, FileMode.Create, FileAccess.Write)) {
                //        Serializer.Serialize(file, model);
                //    }
                //}
            });

            // export the final model and execute it on the training set
            var executionEngine = graph.CreateExecutionEngine(bestGraph ?? engine.Graph);
            var output = await executionEngine.Execute(testData).ToListAsync();
            Console.WriteLine($"Final accuracy: {output.Average(o => o.CalculateError(accuracyMetric)):P2}");

            // execute the model with a single image
            var firstRow = await Test[0];
            var tensor = (IReadOnlyTensor3D<float>) firstRow[0];
            var singleData = graph.CreateDataSource([tensor.Create(context.LinearAlgebraProvider)]);
            var result = (await executionEngine.Execute(singleData).First());
            var prediction = result.Output[0].GetMinAndMaxValues().MaxIndex;
            var expectedPrediction = ((IReadOnlyVector<float>)firstRow[1]).GetMinAndMaxValues().MaxIndex;
            Console.WriteLine($"Final model predicted: {prediction}, expected {expectedPrediction}");
            return bestGraph;
        }
    }
}
