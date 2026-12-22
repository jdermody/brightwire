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
BrightData.Cuda adds GPU based tensor computation to Bright Data.

To use this library you will need to have a GPU that supports CUDA and to have installed [NVIDIA CUDA Toolkit 12 or 13](https://developer.nvidia.com/cuda-downloads).

Windows and Linux are supported - the native libraries (driver API, cuBLAS, cuSOLVER) are resolved automatically, with CUDA 12/13 fallbacks on both platforms.

# Features

## Linear Algebra Provider
- Drop-in `LinearAlgebraProvider<float>` implementation that runs entirely on the GPU via the CUDA driver API
- Supports vectors, matrices, 3D tensors and 4D tensors
- Deterministic reductions via cuBLAS atomics mode configuration
- Configurable cuBLAS math mode (defaults to TF32 tensor-op math for the precision/performance trade-off)

## GPU Kernels
- Custom PTX kernels for element-wise and matrix operations, compiled for compute capabilities sm_75 through sm_121
- Automatic kernel selection: the provider detects the GPU's compute capability and loads the matching PTX file, falling back to a general-purpose kernel
- Kernel operations include: pointwise multiply/divide, in-place add/subtract, row/column add/multiply, activation functions (sigmoid, tanh, ReLU, leaky ReLU) and their derivatives, softmax, reductions (sum, min/max, std dev), distances (Euclidean, Manhattan, cosine), matrix split/concatenate, transpose, diagonal, normalization, scaling, convolution padding/removal, im2col/reverse im2col, max pooling/reverse max pooling

## cuBLAS Operations
- Matrix-matrix multiply (SGEMM), matrix-vector multiply (SGEMV), strided batched GEMM
- Vector operations: dot product, axpy, copy, norm (L2)
- Matrix transpose via GEAM
- Deterministic atomics mode to ensure reproducible results

## cuSOLVER Operations
- Singular value decomposition (SVD) via `cusolverDnSgesvd`

## Memory Management
- Pooled device memory allocation with reference counting
- Automatic memory reuse through a `MemoryPool`
- Scoped tensor segments with `IDeviceMemoryPtr` lifetime management
- Device memory block tracking with leak detection in debug builds

## Multi-threading
- Thread binding via `BindThread()` for using the same CUDA provider from multiple threads
- CUDA context push/pop for multi-GPU scenarios
- Thread-safe convolution data caching

## Usage

```csharp
// Set the CUDA provider on a Bright Data context
var context = new BrightDataContext();
context.UseCuda();

// Or with a custom kernel path
context.UseCuda("path/to/brightwire_86.ptx");

// Create tensors - they automatically live on the GPU
var lap = context.LinearAlgebraProvider;
var vector = lap.CreateVector(new float[] { 1, 2, 3, 4 });
var matrix = lap.CreateMatrix(2, 3, new float[] { 1, 2, 3, 4, 5, 6 });
var result = matrix.Multiply(vector);
```

# Compiling CUDA Kernels

To compile the CUDA kernels from source you will need the CUDA Toolkit installed for a supported version of Visual Studio.

**IMPORTANT:** You will need to have installed a C++ compiler as part of your Visual Studio installation.

Open a Visual Studio *x64* native tools command prompt to the `cuda` directory (containing `brightwire.cu`) and execute:

```
nvcc brightwire.cu -use_fast_math -ptx -m 64 -arch sm_75 -o brightwire.ptx
```

The `-arch` flag can be modified as appropriate for your GPU, as described in the [CUDA Compiler Driver NVCC documentation](http://docs.nvidia.com/cuda/cuda-compiler-driver-nvcc/index.html).

Pre-built PTX kernels for compute capabilities 7.5 through 12.1 are included in the `cuda` directory and are copied to the output directory automatically.

# Related Libraries
- **BrightData** - Data table, data processing and data analysis library
- **BrightData.MKL** - Intel MKL based tensor computation (CPU alternative to CUDA)