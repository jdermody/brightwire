using System;
using System.Linq;
using System.Threading.Tasks;
using BrightData;
using BrightWire;
using BrightWire.Models;

namespace ExampleCode.DataTableTrainers
{
    internal class MnistVectorTrainer(IDataTable training, IDataTable test) : DataTableTrainer(null, training, test)
    {
        public async Task<ExecutionGraphModel?> TrainingFeedForwardNeuralNetwork(
            uint hiddenLayerSize, 
            uint numIterations, 
            float trainingRate,
            uint batchSize
        ) {
            _context.LinearAlgebraProvider.BindThread();
            var graph = Training.Context.CreateGraphFactory();
            var trainingData = await graph.CreateDataSource(Training);

            // the network ends with a softmax activation, so train with the categorical (softmax) cross
            // entropy loss; accuracy is still reported via the one hot encoding metric below
            var errorMetric = graph.ErrorMetric.CreateCategoricalCrossEntropy(trainingData.GetOutputSizeOrThrow());
            var accuracyMetric = graph.ErrorMetric.OneHotEncoding;

            // configure the network properties
            graph.CurrentPropertySet
                .Use(graph.GradientDescent.Adam)
                .Use(graph.GaussianWeightInitialisation(false, 0.1f, GaussianVarianceCalibration.SquareRoot2N))
            ;

            // create the training engine and schedule a training rate change
            var engine = graph.CreateTrainingEngine(trainingData, errorMetric, trainingRate, batchSize);
            engine.LearningContext.ScheduleLearningRate(Convert.ToUInt32(numIterations * 0.75), trainingRate / 3);

            // create the network
            graph.Connect(engine)
                .AddFeedForward(outputSize: hiddenLayerSize)
                .Add(graph.LeakyReluActivation())
                //.AddDropOut(dropOutPercentage: 0.5f)
                .AddFeedForward(outputSize: trainingData.GetOutputSizeOrThrow())
                .Add(graph.SoftMaxActivation())
                .AddBackpropagation()
            ;

            // train the network for twenty iterations, saving the model on each improvement
            ExecutionGraphModel? bestGraph = null;
            var testData = trainingData.CloneWith(Test);
            await engine.Train(numIterations, testData, model => bestGraph = model.Graph);

            // export the final model and execute it on the training set
            var executionEngine = graph.CreateExecutionEngine(bestGraph ?? engine.Graph);
            var output = await executionEngine.Execute(testData).ToListAsync();
            Console.WriteLine($"Final accuracy: {output.Average(o => o.CalculateError(accuracyMetric)):P2}");

            return bestGraph;
        }
    }
}
