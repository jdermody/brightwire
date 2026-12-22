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
BrightData.MKL adds Intel MKL based tensor computation to Bright Data.

To use this library you will need to have an Intel CPU that supports MKL.

# Features

## Linear Algebra Provider
- Drop-in `LinearAlgebraProvider<float>` implementation that runs on Intel MKL
- Supports vectors, matrices, 3D tensors and 4D tensors
- Optimized for Intel CPUs with MKL support

## MKL Operations
- Matrix-matrix multiply (SGEMM)
- Matrix-vector multiply (SGEMV)
- Vector operations: dot product, axpy, copy, norm
- Matrix transpose

## Memory Management
- Efficient memory allocation using MKL allocator
- Automatic memory reuse

## Threading
- Thread-safe operations leveraging MKL's threading capabilities

# Usage

```csharp
// Set the MKL provider on a Bright Data context
var context = new BrightDataContext();
context.UseMkl();

// Create tensors - they automatically use MKL acceleration
var lap = context.LinearAlgebraProvider;
var vector = lap.CreateVector(new float[] { 1, 2, 3, 4 });
var matrix = lap.CreateMatrix(2, 3, new float[] { 1, 2, 3, 4, 5, 6 });
var result = matrix.Multiply(vector);
```

# Related Libraries
- **BrightData** - Data table, data processing and data analysis library
- **BrightData.Cuda** - GPU based tensor computation (CUDA alternative to MKL)