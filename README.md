![image](https://user-images.githubusercontent.com/1952388/177148366-bb4f2d2f-92af-4f60-a0de-ce5e3b08f135.png)

*Bright Wire* is an extensible machine learning library for .NET with optional MKL and GPU support (via CUDA).

## Getting Started

*Bright Wire* is a .net 10 class library.

The previous .net 4.6 version can be found here: https://github.com/jdermody/brightwire-v2

*Bright Wire* runs "out of the box" with its own vectorised linear algebra library.

If you have a NVIDIA GPU then you can also use GPU based computation. You will need to install
[NVIDIA CUDA Toolkit](https://developer.nvidia.com/cuda-downloads) 
(and have a [Kepler or better NVIDIA GPU](https://en.wikipedia.org/wiki/CUDA#GPUs_supported)).

To enable higher performance CPU based computation on Intel hardware, *Bright Wire* also supports the Intel Math Kernel Library (MKL).

## Tutorials

* [Getting Started](https://github.com/jdermody/brightwire/wiki/0.-Getting-Started)
* [Introduction](https://github.com/jdermody/brightwire/wiki/01.-Introduction)
* [Classification Overview](https://github.com/jdermody/brightwire/wiki/02.-Classification-Overview)
* [Building a Simple Language Model](https://github.com/jdermody/brightwire/wiki/03.-Generating-Text-with-Markov-Chains)
* [Recognising Handwritten Digits (MNIST)](https://github.com/jdermody/brightwire/wiki/04.-Recognising-Handwritten-Digits-(MNIST))
* [Sentiment Analysis](https://github.com/jdermody/brightwire/wiki/05.-Sentiment-Analysis)
* [Text Clustering](https://github.com/jdermody/brightwire/wiki/06.-Text-Clustering-Four-Ways)
* [Simple Recurrent Neural Networks](https://github.com/jdermody/brightwire/wiki/07.-Teaching-a-Recurrent-Neural-Net-Binary-Addition)
* [GRU Recurrent Neural Networks](https://github.com/jdermody/brightwire/wiki/08.-GRU-Recurrent-Neural-Networks)
* [Sequence to Sequence Neural Networks with LSTM](https://github.com/jdermody/brightwire/wiki/09.-Sequence-to-Sequence-with-LSTM)
* [Convolutional Neural Networks](https://github.com/jdermody/brightwire/wiki/10.-Convolutional-Neural-Networks)

### Train a classifier with three outputs

Use one input vector column and one target vector column. Each target vector has one entry per class. Set the entry for the correct class to `1` and the other entries to `0`. `CreateTwoColumnVectorTableBuilder` marks the second column as the target.

Each training row labels three numbers with their count of distinct values. This example uses the `BrightWire` project from this checkout in a .NET 10 console app.

```csharp
using System;
using BrightData;
using BrightWire;
using BrightWire.TrainingData.Helper;

using var context = new BrightDataContext(randomSeed: 123);
var builder = context.CreateTwoColumnVectorTableBuilder(inputSize: 3, outputSize: 3);
builder.AddRow(new float[] { 0, 0, 0 }, new float[] { 1, 0, 0 });
builder.AddRow(new float[] { 0, 1, 0 }, new float[] { 0, 1, 0 });
builder.AddRow(new float[] { 0, 1, 2 }, new float[] { 0, 0, 1 });
using var table = await builder.BuildInMemory();

var graph = context.CreateGraphFactory();
graph.CurrentPropertySet.Use(graph.GradientDescent.Adam);
var data = await graph.CreateDataSource(table);
var engine = graph.CreateTrainingEngine(data, graph.ErrorMetric.OneHotEncoding, 0.1f, 3);
graph.Connect(engine)
    .AddFeedForward(outputSize: data.GetOutputSizeOrThrow())
    .Add(graph.SoftMaxActivation())
    .AddBackpropagation();

await engine.Train(100, data);
var model = graph.CreateExecutionEngine(engine.Graph);
await foreach (var result in model.Execute([0f, 1f, 0f]))
{
    var scores = result.Output[0];
    Console.WriteLine(scores.GetMinAndMaxValues().MaxIndex + 1);
}
```

`result.Output[0]` contains all three scores for the first input. The index of the largest score selects the predicted class. This example adds `1` because its class labels are `1`, `2`, and `3`. The [MNIST vector trainer](ExampleCode/DataTableTrainers/MNISTVectorTrainer.cs) uses one-hot targets for ten classes.

## Nuget Installation

To install the cpu version (no CUDA support) use:

```
Install-Package BrightWire
```
### MKL
To add MKL support use:

```
Install-Package BrightWire
Install-Package BrightData.MKL
```
then install the MKL.NET nuget installation for your OS, for example `Install-Package MKL.NET.win-x64`

### CUDA
To add CUDA support use:

```
Install-Package BrightWire
Install-Package BrightData.Cuda
```

## Features

### Neural Networks
* Feed Forward, Convolutional, Bidirectional and Sequence to Sequence (seq2seq) network architectures
* LSTM, GRU, Simple, Elman and Jordan recurrent neural networks
* L2, Dropout and DropConnect regularisation
* Relu, LeakyRelu, Sigmoid, Tanh and SoftMax activation functions
* Gaussian, Xavier and Identity weight initialisation
* Cross Entropy, Quadratic and Binary cost functions
* Momentum, NesterovMomentum, Adagrad, RMSprop and Adam gradient descent optimisations
* Self attention

### Bayesian
* Naive Bayes
* Multinomial Bayes
* Multivariate Bernoulli
* Markov Models

### Unsupervised
* K Means clustering
* Hierarchical clustering
* Non Negative Matrix Factorisation
* Random Projection

### Tree Based
* Decision Trees
* Random Forest

### Ensemble Methods
* Stacking

### Other
* K Nearest Neighbour classification
* In-memory and file based data processing
