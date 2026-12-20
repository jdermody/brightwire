```
  _          _       _     _         _       _        
 | |__  _ __(_) __ _| |__ | |_    __| | __ _| |_ __ _ 
 | '_ \| '__| |/ _` | '_ \| __|  / _` |/ _` | __/ _` |
 | |_) | |  | | (_| | | | | |_  | (_| | (_| | || (_| |
 |_.__/|_|  |_|\__, |_| |_|\__|  \__,_|\__,_|\__\__,_|
               |___/                                  
```

# Bright Wire
http://www.jackdermody.net/brightwire
Copyright (c) 2016-2026 Jack Dermody - Open Source MIT License

# About
Bright Data is a data table, data processing and data analysis library for .NET.

Data tables are immutable and can be stored either in memory or on disk and can be used as the input to Bright Wire's machine learning graph.

Data tables can contain tensors (including vectors and matrices), binary data, strings, sparse vectors and numbers.

Tensor based linear algebra uses hardware acceleration when possible.

# Features

## Data Tables
- Immutable, structured tabular data with row-oriented or column-oriented storage
- In-memory or disk-backed storage - composite buffers hold data in memory up to a pre-specified limit, then store the remainder in temp files
- Async-first API: typed cell access, row fetch and `IAsyncEnumerable` row enumeration
- 20+ column types: booleans, all signed/unsigned integer widths, float, double, decimal, strings, dates, times, binary data, index lists, weighted index lists, vectors, matrices and 3D/4D tensors
- Table and column metadata stores, persisted alongside the data
- Data type specifications with validation predicates for schema checking
- Table builder for creating columns (including fixed-size vector, matrix, 3D and 4D tensor columns) and writing tables to streams
- Built-in CSV parser and binary type encoder

## Buffers, Conversion and Vectorisation
- Appendable, block-based buffers with distinct item tracking and stream serialization
- Read-only buffers backed by memory, file or stream block readers
- Type conversion pipeline between all supported column types: casting, custom functions, categorical indexing, one-hot encoding, normalization and object/string conversion
- Buffer operations: copy, indexed copy, many-to-many copy, mutations and aggregations (sum, average, min, max)
- Vectorisers for numeric, categorical index, index list, weighted index list, one-hot, boolean and tensor data

## Data Analysis
- Numeric analysis: mean, sample and population variance/standard deviation, min, max, median, mode, distinct counts, L1/L2 norms, NaN and infinity counts
- String frequency analysis, date/time analysis and index analysis
- Data normalization: standard deviation, Euclidean, Manhattan and feature scaling (0..1)

## Strings and Indexing
- String tables and indexers backed by dictionaries, frozen dictionaries or tries (including tokenized tries), with overflow handling
- Index lists and weighted index lists for sparse data
- Bit vectors for binary data

## Linear Algebra and Tensors
- Generic vectors, matrices, 3D and 4D tensors with hardware acceleration via pluggable linear algebra providers (default CPU, Intel MKL, NVIDIA CUDA)
- Array-pool backed tensor segments with reference counting and scoped disposal
- Element-wise and in-place arithmetic, pointwise multiply/divide, unary math functions and activation functions (sigmoid, tanh, ReLU, leaky ReLU, softmax and their derivatives), mapping, clamping, rounding and L1 regularisation
- Reductions and distances: sum, average, min/max, L1/L2 norms, standard deviation, dot product, and Euclidean, cosine, Manhattan, mean squared, squared Euclidean, angular and inner product distances
- Matrix operations: matrix and matrix-vector multiplication, fused multiply-with-bias, transpose, diagonal, row/column sums, splits, concatenations, row/column extraction and singular value decomposition (SVD)
- Convolution support on 3D/4D tensors: padding, im2col/reverse im2col, max pooling and reverse max pooling
- Reshaping between vector, matrix, 3D and 4D views of the same data
- Cost functions with gradients: mean squared error, mean absolute error, Huber loss, cross entropy, categorical cross entropy and hinge loss
- Clustering: K-means, hierarchical agglomerative clustering and non-negative matrix factorisation

## Vector Similarity Search
- Vector sets with in-memory or disk-backed storage
- Pluggable index strategies: flat/brute force, KNN search, HNSW (hierarchical navigable small world), bit vector (binary), random projection and pre-calculated embeddings
- Nearest neighbour ranking, closest-vector lookup and KNN search
- KD-tree, ball tree and distance cache helpers

## Graphs
- Read-only, mutable, directed, undirected, multi-directed (with edge data) and weighted graph types
- Depth-first and breadth-first search, topological sort, in/out degree
- Probabilistic nearest neighbour search on weighted graphs
- Hierarchical navigable small world graphs for approximate search

## Distributions
- Sampling from Bernoulli, binomial, categorical, discrete uniform, exponential and normal distributions

## Infrastructure
- Binary serialization of data types
- Progress notification and cancellable long-running operations
- Thread-safe random number generation with optional seeding via the data context
- Targets .NET 10, built on high-performance span/memory based APIs

# Related Libraries
BrightData.MKL (MKL support)
BrightData.Cuda (GPU support - via CUDA)

If using MKL also install the MKL.NET nuget installation for your OS, for example `Install-Package MKL.NET.win-x64`