```
  _          _       _     _              _
 | |__  _ __(_) __ _| |__ | |_  __      _(_)_ __ ___
 | '_ \| '__| |/ _` | '_ \| __| \ \ /\ / / | '__/ _ \
 | |_) | |  | | (_| | | | | |_   \ V  V /| | | |  __/
 |_.__/|_|  |_|\__, |_| |_|\__|   \_/\_/ |_|_|  \___|
               |___/
```

Bright Wire - http://www.jackdermody.net/brightwire
Copyright (c) 2016-2026 Jack Dermody - Open Source MIT License

---

Bright Wire is an extensible machine learning library for .NET with optional MKL and GPU support (via CUDA).

Bright Wire uses a directed graph based system of nodes and "wires" to create learning algorithms composed of modular components.

Data flows into the graph from data tables and flows through wires into nodes.

Nodes can adjust their parameters based on the forward and backward (backpropagation) signals that flow through the graph.

Nodes can also perform actions (such as copying memory into named slots), transform the input signal, combine multiple input signals, and propagate signals to any number of connected nodes.

It is possible to combine existing predefined node types into novel graph architectures, and to extend Bright Wire with additional node types to implement new machine learning algorithms entirely.

## Getting started

Bright Wire runs "out of the box" with its own vectorised linear algebra engine; you can swap in Intel MKL or NVIDIA CUDA for speed. Everything hangs off a `BrightDataContext`, which owns the linear-algebra provider and the random seed:

```csharp
using var context = new BrightDataContext();   // optionally pass a random seed

context.UseMkl();                              // optional: Intel MKL back end
context.UseCuda();                             // optional: NVIDIA CUDA back end

// a factory that builds and trains neural network graphs against the context
var graph = context.CreateGraphFactory();
```

There are two levels of API: one-line **trainer extension methods** for the standard classifiers and clusterers, and a lower-level **graph builder** (`WireBuilder`) that assembles arbitrary networks from nodes and wires.

## Neural networks

### Feed-forward, one call

The `TrainSimpleNeuralNetwork` extension builds and trains a single-hidden-layer network and returns the best graph seen:

```csharp
var errorMetric = graph.ErrorMetric.BinaryClassification;

var model = await graph.TrainSimpleNeuralNetwork(
    trainingTable, testTable, errorMetric,
    learningRate: 0.5f, batchSize: 4,
    hiddenLayerSize: 4, numIterations: 100,
    activation: g => g.SigmoidActivation(),
    gradientDescent: g => g.RmsProp,
    weightInitialisation: g => g.Gaussian
);

var engine = graph.CreateExecutionEngine(model);
var results = await engine.Execute(await graph.CreateDataSource(testTable)).ToListAsync();
```

### Composing any graph

`graph.Connect(engine)` hands back a `WireBuilder`; each `Add…` call appends a node to the forward pass, closed off by a backpropagation node. Gradient descent and weight initialisation are chosen on `CurrentPropertySet`:

```csharp
graph.CurrentPropertySet
    .Use(graph.RmsProp())                                                              // gradient descent
    .Use(graph.GaussianWeightInitialisation(true, 0.1f, GaussianVarianceCalibration.SquareRoot2N));

var trainingData = await graph.CreateDataSource(trainingTable);
var testData = trainingData.CloneWith(testTable);
var engine = graph.CreateTrainingEngine(trainingData, graph.ErrorMetric.OneHotEncoding, learningRate: 0.03f, batchSize: 128);

graph.Connect(engine)
    .AddFeedForward(128)
    .Add(graph.TanhActivation())
    .AddFeedForward(engine.DataSource.GetOutputSizeOrThrow())
    .Add(graph.TanhActivation())
    .AddBackpropagation();

await engine.Train(20, testData);   // keeps the best graph seen across epochs
```

### Recurrent, convolutional and sequence-to-sequence

Recurrent layers keep state across the sequence; `AddBackpropagationThroughTime` unrolls the error signal and `AddRecurrentBridge` stacks one recurrent layer onto another:

```csharp
graph.Connect(engine)
    .AddGru(30, "layer1")                                  // or AddSimpleRecurrent / AddLstm / AddElman / AddJordan
    .AddRecurrentBridge("layer1", "layer2")
    .AddGru(30, "layer2")
    .AddFeedForward(engine.DataSource.GetOutputSizeOrThrow())
    .Add(graph.SoftMaxActivation())
    .AddBackpropagationThroughTime();

engine.LearningContext.ScheduleLearningRate(15, 0.003f);   // per-epoch learning-rate schedule
await engine.Train(50, testData);
```

Convolution uses `AddConvolutional` with `AddMaxPooling`; sequence-to-sequence networks pivot encoder state into a decoder with `AddSequenceToSequencePivot`; `AddBatchNormalisation`, `AddDropOut` and `AddDropConnect` add normalisation and regularisation to any of these.

## Bayesian & Markov models

```csharp
// naive bayes trains straight from an IDataTable whose last column is the classification label
NaiveBayes nb = await table.TrainNaiveBayes();
var classifier = nb.CreateClassifier();
await foreach (var (row, classifications) in classifier.Classify(testTable))
    Console.WriteLine(classifications.GetBestClassification());

// multinomial (long documents) and Bernoulli (short documents) variants train
// from an IndexList feature column:
MultinomialNaiveBayes mnb = await table.TrainMultinomialNaiveBayes();
```

Markov models generate text by sampling the transitions recorded for a sliding window of observations:

```csharp
var trainer = context.CreateMarkovTrainer3<string>(null);   // window of 3
foreach (var sentence in sentences)
    trainer.Add(sentence);
var markov = trainer.Build();

var transitions = markov.AsDictionary.GetTransitions(first, second, third);
```

## Instance-based & tree-based classifiers

```csharp
var knn = await trainingTable.TrainKNearestNeighbours();
var knnClassifier = knn.CreateClassifier(context.LinearAlgebraProvider, k: 3);

DecisionTree tree = trainingTable.TrainDecisionTree();
RandomForest forest = await trainingTable.TrainRandomForest(b: 500);   // a forest of 500 trees

var row = (await testTable.GetAllRows())[0];
Console.WriteLine(forest.CreateClassifier().Classify(row).GetBestClassification());
```

## Unsupervised learning

Vectors can be clustered with k-means, non-negative matrix factorisation (non-negative data only) or hierarchical agglomeration; `CreateRandomProjection` reduces dimensionality before clustering:

```csharp
// feature vectors - build these from your data (e.g. from term/document matrices)
IReadOnlyVector<float>[] vectors =
[
    context.CreateReadOnlyVector(0f, 0f), context.CreateReadOnlyVector(0.1f, 0.2f),
    context.CreateReadOnlyVector(5f, 5f), context.CreateReadOnlyVector(5.2f, 4.9f),
];

uint[][] kmeans       = vectors.KMeansCluster(context, k: 2);
uint[][] nnmf         = vectors.Nnmf(context.LinearAlgebraProvider, k: 2);
uint[][] hierarchical = vectors.HierarchicalCluster(k: 2);
```

## Reference: building blocks

These are the plug-in strategies and node types you can drop into any graph:

- **Activations:** `SigmoidActivation`, `TanhActivation`, `ReluActivation`, `LeakyReluActivation`, `SoftMaxActivation`, `GeluActivation`
- **Error metrics:** `graph.ErrorMetric.{OneHotEncoding, BinaryClassification, CrossEntropy, Quadratic, MeanAbsoluteError, RootMeanSquaredError, Perplexity}`, plus `CreateCategoricalCrossEntropy` / `CreateMaskedCategoricalCrossEntropy`
- **Gradient descent:** `graph.GradientDescent.{RmsProp, Adam, AdaGrad, Momentum, NesterovMomentum}` (plain stochastic gradient descent is also available), with L1/L2 weight regularisation and `AddDropOut` / `AddDropConnect`
- **Weight initialisation:** `graph.WeightInitialisation.{Gaussian, Xavier, Identity, Ones, Zeroes}`
- **Layers & nodes:** `AddFeedForward`, `AddTiedFeedForward`, `AddConvolutional`, `AddMaxPooling`, `AddBatchNormalisation`, `AddLayerNorm`, `AddSimpleRecurrent`, `AddGru`, `AddLstm`, `AddElman`, `AddJordan`, `AddRecurrentBridge`, `AddSequenceToSequencePivot`, `AddSelfAttention`, `AddMultiHeadSelfAttention`, `AddTransformerBlock`, `AddPositionalEmbedding`, `AddSinusoidalPositionalEmbedding`, `AddResidualCapture` / `AddResidualAdd`, `AddLastRow`, `AddOutput`, `AddBackpropagation`, `AddBackpropagationThroughTime`, plus forward/backward action and memory nodes
- **Serialisation:** graphs (`ExecutionGraphModel`) and every statistical model round-trip to disk

## Transformers

Recent additions bring decoder-only ("nanoGPT"-style) transformer support to the execution graph. Each building
block below is an ordinary graph node, so it can be wired up by hand through the `WireBuilder` or composed into a
full block with a single call. The maths follows *Attention Is All You Need* (https://arxiv.org/abs/1706.03762) and
the GPT line of models.

```csharp
var engine = graph.CreateTrainingEngine(blockTrainingData, errorMetric, learningRate: 0.01f, batchSize: 16);
graph.Connect(engine)
    .AddFeedForward(dModel, "embed")                                          // token embedding
    .AddPositionalEmbedding(blockSize)                                        // learned positions
    .AddTransformerBlock(numHeads: 2, ffnMultiplier: 4, causal: true, blockSize, name: "block")
    .AddFeedForward(vocabSize, "unembed")                                     // unembedding -> logits
    .Add(graph.SoftMaxActivation())
    .AddBackpropagation();

engine.LearningContext.GradientClipNorm = 1.0f;                              // stabilisers for longer runs
engine.LearningContext.WeightDecay = 0.1f;
await engine.Train(iterations, blockTestData);
```

### Attention

- **Multi-head self-attention** (`AddMultiHeadSelfAttention` / `CreateMultiHeadSelfAttention`): scaled dot-product
  attention where the model dimension is split into independent heads (`dModel` must be divisible by `numHeads`).
  The model dimension is preserved, so the layer can be chained without a size change. Supports causal masking
  (position `i` only attends to `j <= i`) for next-token training, and a block-diagonal mask (`blockSize`) so that
  stacked mini-batch samples do not attend across sample boundaries.
- **Single-head self-attention** (`AddSelfAttention(uint attentionSize)` / `CreateSelfAttention`): Transformer-style
  scaled dot-product attention (the earlier, non-multi-head form).
- **Shared attention maths** (`AttentionMath`): the forward/backward scaled dot-product routine shared by both
  attention nodes, including an **incremental KV-cache primitive** (`ForwardHeadIncremental`) that reproduces
  causal attention for new query rows against an accumulated K/V cache — the per-token building block for cached
  generation (`O(past × headDim)` per step instead of recomputing the whole sequence).

### Normalisation and positional information

- **Layer normalisation** (`AddLayerNorm` / `CreateLayerNorm`): per-row feature-dimension normalisation with learned
  gain and bias (identity-initialised), size-preserving.
- **Learned positional embedding** (`AddPositionalEmbedding` / `CreatePositionalEmbedding`): a `blockSize × dModel`
  table added element-wise to the signal (nanoGPT-style, trainable).
- **Sinusoidal positional embedding** (`AddSinusoidalPositionalEmbedding` / `CreateSinusoidalPositionalEmbedding`):
  the parameter-free original-Transformer formula — the A/B counterpart to the learned table.

### Residual connections and block composition

- **Residual (skip) connections** (`AddResidualCapture` / `AddResidualAdd`): a capture/add node pair that stashes the
  input signal in per-sequence graph-context data and adds it back downstream, producing the correct two-path residual
  gradient. Slot names must be unique per block instance.
- **Composed transformer block** (`AddTransformerBlock`): builds a full pre-LayerNorm block in one call —
  `ResidualCapture → LayerNorm → MHA → ResidualAdd → ResidualCapture → LayerNorm → FFN(4d) → GELU → FFN(d) → ResidualAdd → LayerNorm`.
  Size-preserving; pass a distinct `name` for each block when stacking several.

### Output and loss

- **GELU activation** (`AddGelu`): Gaussian Error Linear Unit activation (https://arxiv.org/abs/1606.08415),
  available on CPU and GPU.
- **Tied (weight-shared) unembedding** (`AddTiedFeedForward` / `CreateTiedFeedForward`): reuses an embedding layer's
  weight matrix (transposed) for the output projection, halving the embedding parameters.
- **Last-row reduction** (`AddLastRow` / `LastRow`): keeps only the last row of each block of `blockSize` rows,
  reducing a stacked block-mode signal to one row per sample (the many-to-one classification mode), with an exact
  adjoint backprop so dropped positions receive zero gradient.
- **Masked categorical cross-entropy** (`CategoricalCrossEntropy.Masked`): a cross-entropy variant whose all-zero
  target rows contribute no error signal — the BrightWire equivalent of PyTorch's `ignore_index`, used for prompt
  masking in supervised fine-tuning.

### Training stabilisers

- **Gradient clipping** (`ILearningContext.GradientClipNorm`): rescales every accumulated error in a mini-batch so the
  combined global (Frobenius) norm stays under a threshold — the standard guard against loss spikes.
- **Weight decay** (`ILearningContext.WeightDecay`): a coupled L2 penalty (`-λ·W`) applied to weight errors during
  `ApplyUpdates`, shrinking weights over longer runs.

### Training modes

The `TransformerTrainer` example demonstrates the same composed block and block-shaped data source across several
modes — many-to-many next-token pretraining (default), one-to-one, one-to-many, many-to-one (via `AddLastRow`),
and a weight-tied unembedding variant that also exercises gradient clipping and weight decay.
