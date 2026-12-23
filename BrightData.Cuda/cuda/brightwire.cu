//Includes for IntelliSense 
#define _SIZE_T_DEFINED
#ifndef __CUDACC__
#define __CUDACC__
#endif
#ifndef __cplusplus
#define __cplusplus
#endif

#include <cuda.h>
#include <device_launch_parameters.h>
#include "float.h"
#include <builtin_types.h>
#include <vector_functions.h>

#define BLOCKSIZE 32
#define N BLOCKSIZE*BLOCKSIZE
#define BIT_POSITIVE_INFINITY 0x7f800000
#define BIT_NEGATIVE_INFINITY 0xff800000
#define NEG_INF __int_as_float(BIT_NEGATIVE_INFINITY)
#define POS_INF __int_as_float(BIT_POSITIVE_INFINITY)

typedef unsigned int uint;

extern "C"
{
    // 1 = non-finite (NaN/Inf), 0 = finite. Host IsFinite() sums this flag buffer
    // with cublasSasum and reports finite only when the sum is zero.
    __global__ void IsFinite(const float* __restrict a, float* __restrict b, uint size, uint ai)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            b[index] = isfinite(a[index * ai]) ? 0 : 1;
        }
	}

    __global__ void Scale(float* __restrict a, uint size, float scale, uint ai)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            a[index * ai] *= scale;
        }
	}

	__global__ void PointwiseMultiply(const float* __restrict a, float* __restrict b, uint size, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            b[index * bi] *= a[index * ai];
        }
	}

	__global__ void PointwiseDivide(const float* __restrict a, float* __restrict b, uint size, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            b[index * bi] = a[index * ai] / b[index * bi];
        }
	}

	__global__ void Sqrt(const float* __restrict a, float* __restrict b, uint size, float valueAdjustment, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            b[index * bi] = sqrtf(a[index * ai] + valueAdjustment);
        }
	}

	__global__ void AddInPlace(float* __restrict a, const float* __restrict b, uint size, float coefficient1, float coefficient2, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            a[index * ai] = (a[index * ai] * coefficient1) + (b[index * bi] * coefficient2);
        }
	}

	__global__ void SubtractInPlace(float* __restrict a, const float* __restrict b, uint size, float coefficient1, float coefficient2, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            a[index * ai] = (a[index * ai] * coefficient1) - (b[index * bi] * coefficient2);
        }
	}

    __global__ void AddToEachRow(float* __restrict a, const float* __restrict b, uint rows, uint columns)
	{
        for (uint j = blockDim.x * blockIdx.x + threadIdx.x; j < columns; j += blockDim.x * gridDim.x) {
            for (uint i = blockDim.y * blockIdx.y + threadIdx.y; i < rows; i += blockDim.y * gridDim.y) {
                a[j * rows + i] += b[j];
            }
        }
	}

	__global__ void AddToEachColumn(float* __restrict a, const float* __restrict b, uint rows, uint columns)
	{
        for (uint j = blockDim.x * blockIdx.x + threadIdx.x; j < columns; j += blockDim.x * gridDim.x) {
            for (uint i = blockDim.y * blockIdx.y + threadIdx.y; i < rows; i += blockDim.y * gridDim.y) {
                a[j * rows + i] += b[i];
            }
        }
	}

    __global__ void MultiplyByEachRow(float* __restrict a, const float* __restrict b, uint rows, uint columns)
	{
        for (uint j = blockDim.x * blockIdx.x + threadIdx.x; j < columns; j += blockDim.x * gridDim.x) {
            for (uint i = blockDim.y * blockIdx.y + threadIdx.y; i < rows; i += blockDim.y * gridDim.y) {
                a[j * rows + i] *= b[j];
            }
        }
	}

	__global__ void MultiplyByEachColumn(float* __restrict a, const float* __restrict b, uint rows, uint columns)
	{
        for (uint j = blockDim.x * blockIdx.x + threadIdx.x; j < columns; j += blockDim.x * gridDim.x) {
            for (uint i = blockDim.y * blockIdx.y + threadIdx.y; i < rows; i += blockDim.y * gridDim.y) {
                a[j * rows + i] *= b[i];
            }
        }
	}

	__global__ void SubtractRowVector(float* __restrict a, const float* __restrict b, uint rows, uint columns)
	{
        for (uint j = blockDim.x * blockIdx.x + threadIdx.x; j < columns; j += blockDim.x * gridDim.x) {
            for (uint i = blockDim.y * blockIdx.y + threadIdx.y; i < rows; i += blockDim.y * gridDim.y) {
                a[j * rows + i] -= b[i];
            }
        }
	}

	__global__ void TanH(const float* __restrict a, float* __restrict b, uint size, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            b[index * bi] = tanhf(a[index * ai]);
        }
	}

	__global__ void TanHDerivative(const float* __restrict a, float* __restrict b, uint size, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            float ta = tanhf(a[index * ai]);
            b[index * bi] = 1.0f - ta * ta;
        }
	}

	__global__ void Sigmoid(const float* __restrict a, float* __restrict b, uint size, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            b[index * bi] = 1.0f / (1.0f + __expf(-1.0f * a[index * ai]));
        }
	}

	__global__ void SigmoidDerivative(const float* __restrict a, float* __restrict b, uint size, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            float sigmoid = 1.0f / (1.0f + __expf(-1.0f * a[index * ai]));
			b[index * bi] = sigmoid * (1.0f - sigmoid);
        }
	}

	__global__ void RELU(const float* __restrict a, float* __restrict b, uint size, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            float val = a[index * ai];
			b[index * bi] = (val <= 0) ? 0 : val;
        }
	}

	__global__ void RELUDerivative(const float* __restrict a, float* __restrict b, uint size, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            float val = a[index * ai];
			b[index * bi] = (val <= 0) ? 0 : 1;
        }
	}

	__global__ void LeakyRELU(const float* __restrict a, float* __restrict b, uint size, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            float val = a[index * ai];
			b[index * bi] = (val <= 0) ? 0.01f*val : val;
        }
	}

	__global__ void LeakyRELUDerivative(const float* __restrict a, float* __restrict b, uint size, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            float val = a[index * ai];
			b[index * bi] = (val <= 0) ? 0.01f : 1;
        }
	}

	__global__ void GELU(const float* __restrict a, float* __restrict b, uint size, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            float val = a[index * ai];
            // tanh approximation: 0.5 * val * (1 + tanh(sqrt(2/pi) * (val + 0.044715 * val^3)))
            float inner = 0.79788456f * (val + 0.044715f * val * val * val);
			b[index * bi] = 0.5f * val * (1.0f + tanhf(inner));
        }
	}

	__global__ void GELUDerivative(const float* __restrict a, float* __restrict b, uint size, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            float val = a[index * ai];
            float inner = 0.79788456f * (val + 0.044715f * val * val * val);
            float t = tanhf(inner);
            // 0.5(1 + t) + 0.5 * val * (1 - t^2) * sqrt(2/pi) * (1 + 3 * 0.044715 * val^2)
			b[index * bi] = 0.5f * (1.0f + t) + 0.5f * val * (1.0f - t * t) * 0.79788456f * (1.0f + 0.134145f * val * val);
        }
	}

	__global__ void Reverse(const float* __restrict a, float* __restrict b, uint size)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            b[size - index - 1] = a[index];
        }
	}

    // PRECONDITION: b must be zero-initialized before launch (atomicAdd).
    __global__ void SumRows(const float* __restrict a, float* __restrict b, uint rows, uint columns)
	{
        for (uint j = blockDim.x * blockIdx.x + threadIdx.x; j < columns; j += blockDim.x * gridDim.x) {
            for (uint i = blockDim.y * blockIdx.y + threadIdx.y; i < rows; i += blockDim.y * gridDim.y) {
                atomicAdd(b + i, a[j * rows + i]);
            }
        }
	}

    // PRECONDITION: b must be zero-initialized before launch (atomicAdd).
    __global__ void SumColumns(const float* __restrict a, float* __restrict b, uint rows, uint columns)
	{
        for (uint j = blockDim.x * blockIdx.x + threadIdx.x; j < columns; j += blockDim.x * gridDim.x) {
            for (uint i = blockDim.y * blockIdx.y + threadIdx.y; i < rows; i += blockDim.y * gridDim.y) {
                atomicAdd(b + j, a[j * rows + i]);
            }
        }
	}

	__global__ void MemSet(float* a, float val, uint count, uint offset, uint ai)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < count; index += blockDim.x * gridDim.x) {
			a[offset + (index * ai)] = val;
        }
	}

    __global__ void MemCpy(float* __restrict a, const float* __restrict b, uint count, uint offsetA, uint offsetB, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < count; index += blockDim.x * gridDim.x) {
			a[offsetA + (index * ai)] = b[offsetB + (index * bi)];
        }
	}

	// CONTRACT: must be launched with blockDim.x == N (1024). The shared-memory buffer
// and the tid-0 reduction loop assume exactly N threads per block. Do NOT launch
// via Invoke() (occupancy-derived block size) — use InvokeManual() only.
	__global__ void FindMinAndMax(const float* __restrict a, uint count, float* __restrict minBlock, float* __restrict maxBlock, uint ai)
{
uint tidX = threadIdx.x;
		uint blockX = blockIdx.x;
		uint index = blockDim.x * blockX + tidX;

		bool valid = index < count;
		float value = valid ? a[index * ai] : 0.0f;

		// Warp-shuffle reduction over the N lanes, then reduce the 32 warp results.
		// (Previous tid-0 serial loop over N was latency-bound.)
		// OOB lanes contribute FLT_MAX to the min and FLT_MIN to the max, so
		// padding can never win over a real element.
		__shared__ float warpMin[32];
		__shared__ float warpMax[32];
		float lo = valid ? value : FLT_MAX, hi = valid ? value : FLT_MIN;
		for (uint offset = 16; offset > 0; offset >>= 1) {
			float otherLo = __shfl_down_sync(0xffffffffu, lo, offset);
			float otherHi = __shfl_down_sync(0xffffffffu, hi, offset);
			lo = fminf(lo, otherLo);
			hi = fmaxf(hi, otherHi);
		}
		if ((tidX & 31) == 0) {
			warpMin[tidX >> 5] = lo;
			warpMax[tidX >> 5] = hi;
		}
		__syncthreads();
		if (tidX == 0) {
			// Blocks with no valid elements (grid overshoot) must not poison the
			// merged result: write neutral sentinels instead of reading padding.
			uint remaining = (blockX * (uint)N < count) ? count - blockX * (uint)N : 0;
			if (remaining == 0) {
				minBlock[blockX] = FLT_MAX;
				maxBlock[blockX] = FLT_MIN;
			} else {
				float min = warpMin[0], max = warpMax[0];
				for (uint w = 1; w < 32; w++) {
					min = fminf(min, warpMin[w]);
					max = fmaxf(max, warpMax[w]);
				}
				minBlock[blockX] = min;
				maxBlock[blockX] = max;
			}
		}
	}

	// CONTRACT: must be launched with blockDim.x == N (1024). See FindMinAndMax.
	__global__ void FindStdDev(const float* __restrict a, uint count, float mean, float* __restrict stdDev, uint ai)
	{
		uint tidX = threadIdx.x;
		uint blockX = blockIdx.x;
		uint index = blockDim.x * blockX + tidX;

		bool valid = index < count;
		float value = valid ? a[index * ai] : mean;

		// Warp-shuffle reduction (previous tid-0 serial loop over N was latency-bound).
		__shared__ float warpSum[32];
		float total = (value - mean) * (value - mean);
		for (uint offset = 16; offset > 0; offset >>= 1)
			total += __shfl_down_sync(0xffffffffu, total, offset);
		if ((tidX & 31) == 0)
			warpSum[tidX >> 5] = total;
		__syncthreads();
		if (tidX == 0) {
			uint remaining = (blockX * (uint)N < count) ? count - blockX * (uint)N : 0;
			if (remaining == 0) {
				stdDev[blockX] = 0.0f; // grid overshoot: no contribution
			} else {
				float sum = 0.0f;
				for (uint w = 0; w < 32; w++)
					sum += warpSum[w];
				stdDev[blockX] = sum;
			}
		}
	}

	__global__ void Constrain(float* __restrict a, uint count, float min, float max, uint ai)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < count; index += blockDim.x * gridDim.x) {
            uint ind = index * ai;
            float val = a[ind];
			// NaN must be tested first: NaN comparisons are false, so it would
			// otherwise fall through unchanged. Infinities need no special case
			// (they are caught by the < min / > max tests when min/max are finite).
            if (isnan(val))
                a[ind] = 0;
			else if (val < min)
				a[ind] = min;
			else if (val > max)
				a[ind] = max;
        }
	}

    __global__ void RoundInPlace(float* __restrict a, uint count, float lower, float upper, float mid, uint ai)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < count; index += blockDim.x * gridDim.x) {
            uint ind = index * ai;
            float val = a[ind];
			if (val >= mid)
				a[ind] = upper;
			else
				a[ind] = lower;
        }
	}

	__global__ void Pow(const float* __restrict a, float* __restrict b, uint count, float power, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < count; index += blockDim.x * gridDim.x) {
			b[index * bi] = powf(a[index * ai], power);
        }
	}

	__global__ void Diagonal(const float* __restrict a, float* __restrict b, uint rows, uint columns, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < rows && index < columns; index += blockDim.x * gridDim.x) {
            b[index * bi] = a[index * ai * rows + index];
        }
	}

	__global__ void L1Regularisation(float* __restrict a, uint count, float coefficient, uint ai)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < count; index += blockDim.x * gridDim.x) {
            float val = a[index * ai];
            float absVal = fabsf(val);
            if(absVal < coefficient)
                a[index * ai] = 0;
            else {
                float reduced = absVal - coefficient;
                a[index * ai] = (val > 0) ? reduced : -reduced;
            }
        }
	}

	__global__ void PointwiseDivideRows(float* __restrict a, const float* __restrict b, uint rows, uint columns)
	{
        // Same convention as AddToEachRow/MultiplyByEachRow: one divisor per column (j).
        for (uint j = blockDim.x * blockIdx.x + threadIdx.x; j < columns; j += blockDim.x * gridDim.x) {
            for (uint i = blockDim.y * blockIdx.y + threadIdx.y; i < rows; i += blockDim.y * gridDim.y) {
                uint index = j * rows + i;
			    float val = a[index];
			    a[index] = val / b[j];
            }
        }
	}

	__global__ void PointwiseDivideColumns(float* __restrict a, const float* __restrict b, uint rows, uint columns)
	{
        // Same convention as AddToEachColumn/MultiplyByEachColumn: one divisor per row (i).
        for (uint j = blockDim.x * blockIdx.x + threadIdx.x; j < columns; j += blockDim.x * gridDim.x) {
            for (uint i = blockDim.y * blockIdx.y + threadIdx.y; i < rows; i += blockDim.y * gridDim.y) {
                uint index = j * rows + i;
			    float val = a[index];
			    a[index] = val / b[i];
            }
        }
	}

	__global__ void SplitRows(const float* __restrict a, float* __restrict b, float* __restrict c, uint rows, uint columns, uint position)
	{
        for (uint j = blockDim.x * blockIdx.x + threadIdx.x; j < columns; j += blockDim.x * gridDim.x) {
            for (uint i = blockDim.y * blockIdx.y + threadIdx.y; i < rows; i += blockDim.y * gridDim.y) {
                uint index = j * rows + i;
			    float val = a[index];
			    if(j >= position) {
				    uint diff = j - position;
				    c[diff * rows + i] = val;
			    }else
				    b[index] = val;
            }
        }
	}

	__global__ void SplitColumns(const float* __restrict a, float* __restrict b, float* __restrict c, uint rows, uint columns, uint position)
	{
        for (uint j = blockDim.x * blockIdx.x + threadIdx.x; j < columns; j += blockDim.x * gridDim.x) {
            for (uint i = blockDim.y * blockIdx.y + threadIdx.y; i < rows; i += blockDim.y * gridDim.y) {
                float val = a[j * rows + i];
			    if(i >= position) {
				    uint diff = i - position;
				    c[j * (rows-position) + diff] = val;
			    }else
				    b[j * position + i] = val;
            }
        }
	}

	__global__ void ConcatColumns(const float* __restrict a, const float* __restrict b, float* __restrict c, uint rows, uint columns, uint topRowCount, uint bottomRowCount)
	{
        for (uint j = blockDim.x * blockIdx.x + threadIdx.x; j < columns; j += blockDim.x * gridDim.x) {
            for (uint i = blockDim.y * blockIdx.y + threadIdx.y; i < rows; i += blockDim.y * gridDim.y) {
                float val;
			    if(i >= topRowCount)
				    val = b[j * bottomRowCount + i - topRowCount];
			    else
				    val = a[j * topRowCount + i];
			    c[j * rows + i] = val;
            }
        }
	}

	__global__ void ConcatRows(const float* __restrict a, const float* __restrict b, float* __restrict c, uint rows, uint columns, uint leftColumnCount)
	{
        for (uint j = blockDim.x * blockIdx.x + threadIdx.x; j < columns; j += blockDim.x * gridDim.x) {
            for (uint i = blockDim.y * blockIdx.y + threadIdx.y; i < rows; i += blockDim.y * gridDim.y) {
                float val;
			    if(j >= leftColumnCount)
				    val = b[(j-leftColumnCount) * rows + i];
			    else
				    val = a[j * rows + i];
			    c[j * rows + i] = val;
            }
        }
	}

	__global__ void EuclideanDistance(const float* __restrict a, const float* __restrict b, float* __restrict c, uint count, uint ai, uint bi, uint ci)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < count; index += blockDim.x * gridDim.x) {
            float val = a[index * ai] - b[index * bi];
            c[index * ci] = val * val;
        }
	}

	__global__ void ManhattanDistance(const float* __restrict a, const float* __restrict b, float* __restrict c, uint count, uint ai, uint bi, uint ci)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < count; index += blockDim.x * gridDim.x) {
            c[index * ci] = fabs(a[index * ai] - b[index * bi]);
        }
	}

	// PRECONDITION: aa/ab/bb must be zero-initialized before launch (atomicAdd).
	__global__ void CosineDistance(const float* __restrict a, const float* __restrict b, float* __restrict aa, float* __restrict ab, float* __restrict bb, uint count, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < count; index += blockDim.x * gridDim.x) {
			float left = a[index * ai];
			float right = b[index * bi];
			atomicAdd(aa, left * left);
			atomicAdd(ab, left * right);
			atomicAdd(bb, right * right);
        }
	}

	__global__ void Abs(const float* __restrict a, float* __restrict b, uint count, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < count; index += blockDim.x * gridDim.x) {
            b[index * bi] = fabs(a[index * ai]);
        }
	}

	__global__ void Log(const float* __restrict a, float* __restrict b, uint count, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < count; index += blockDim.x * gridDim.x) {
            b[index * bi] = logf(a[index * ai]);
        }
	}

    __global__ void Exp(const float* __restrict a, float* __restrict b, uint count, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < count; index += blockDim.x * gridDim.x) {
            b[index * bi] = __expf(a[index * ai]);
        }
	}

	__global__ void Normalise(float* __restrict a, uint count, float min, float range, uint ai)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < count; index += blockDim.x * gridDim.x) {
            a[index * ai] = (a[index * ai] - min) / range;
        }
	}

	__global__ void SoftmaxVector(const float* __restrict a, float* __restrict b, uint count, float max, uint ai)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < count; index += blockDim.x * gridDim.x) {
            b[index] = __expf(a[index * ai] - max);
        }
	}

	__global__ void VectorAddInPlace(float* __restrict a, uint size, float scalar, uint ai)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            a[index * ai] += scalar;
        }
	}

	__global__ void VectorCopyRandom(const float* __restrict a, float* __restrict b, uint* __restrict c, uint size, uint ai, uint bi)
	{
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
			b[index * bi] += a[c[index] * ai];
        }
	}

	__global__ void CopyToMatrixRows(const float* __restrict* a, float* __restrict b, uint rows, uint columns)
	{
        for (uint j = blockDim.x * blockIdx.x + threadIdx.x; j < columns; j += blockDim.x * gridDim.x) {
            for (uint i = blockDim.y * blockIdx.y + threadIdx.y; i < rows; i += blockDim.y * gridDim.y) {
                float val = a[i][j];
			    b[j * rows + i] = val;
            }
        }
	}

    __global__ void CopyToMatrixColumns(const float* __restrict* a, float* __restrict b, uint rows, uint columns)
	{
        for (uint j = blockDim.x * blockIdx.x + threadIdx.x; j < columns; j += blockDim.x * gridDim.x) {
            for (uint i = blockDim.y * blockIdx.y + threadIdx.y; i < rows; i += blockDim.y * gridDim.y) {
                float val = a[j][i];
                //printf("i:%i(%i) j:%i(%i)\n", i, rows, j, columns);
			    b[j * rows + i] = val;
            }
        }
	}

	__global__ void TensorAddPadding(
        uint size, 
        const float* __restrict a, 
        float* __restrict b, 
        uint rows, 
        uint columns, 
        uint depth, 
        uint count, 
        uint outputRows, 
        uint outputColumns, 
        uint padding
    ) {
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            uint i = index % outputRows;
            uint index2 = index / outputRows;

            uint j = index2 % outputColumns;
            uint index3 = index2 / outputColumns;

            uint k = index3 % depth;
            uint z = index3 / depth;

            float val = 0;
            if(i >= padding && i < (outputRows - padding) && j >= padding && j < (outputColumns - padding)) {
                const float* inputPtr = a + (rows * columns * depth * z) + (rows * columns * k);
                uint aIndex = (j-padding) * rows + (i-padding);
                val = inputPtr[aIndex];

                /*printf("index:%i i:%i(%i) j:%i(%i) k:%i(%i) z:%i(%i) ai:%i val:%f\n", index,
                    i, outputRows,
                    j, outputColumns, 
                    k, depth, 
                    z, count,
                    aIndex, val
                );*/
            }

            float* outputPtr = b + (outputRows * outputColumns * depth * z) + (outputRows * outputColumns * k);
            outputPtr[j * outputRows + i] = val;
        }
	}

	__global__ void TensorRemovePadding(
        uint size, 
        const float* __restrict a, 
        float* __restrict b, 
        uint rows, 
        uint columns, 
        uint depth, 
        uint count, 
        uint outputRows, 
        uint outputColumns, 
        uint padding
    ) {
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            uint i = index % rows;
            uint index2 = index / rows;

            uint j = index2 % columns;
            if(i >= padding && i < (rows-padding) && j >= padding && j < (columns-padding)) {
                uint index3 = index2 / columns;

                uint k = index3 % depth;
                uint z = index3 / depth;

                const float* inputPtr = a + (rows * columns * depth * z) + (rows * columns * k);
                uint aIndex = j * rows + i;
                float val = inputPtr[aIndex];

                float* outputPtr = b + (outputRows * outputColumns * depth * z) + (outputRows * outputColumns * k);
                uint bIndex = (j-padding) * outputRows + (i-padding);
                outputPtr[bIndex] = val;

                /*printf("index:%i i:%i(%i) j:%i(%i) k:%i(%i) z:%i(%i) ai:%i bi:%i val:%f\n", index,
                    i, outputRows,
                    j, outputColumns, 
                    k, depth, 
                    z, count,
                    aIndex, bIndex,
                    val
                );*/
            }
        }
	}

    __global__ void TensorIm2Col(
        uint size, 
        const float* __restrict a, 
        float* __restrict b, 
        const float* __restrict cx, 
        const float* __restrict cy, 
        uint rows,
        uint columns,
        uint depth,
        uint count,
        uint outputRows,
        uint outputColumns,
        uint convolutionCount, 
        uint filterWidth, 
        uint filterHeight,
        uint xStride,
		uint yStride
    ) {
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            uint x = index % filterWidth;
            uint index2 = index / filterWidth;

            uint y = index2 % filterHeight;
            uint index3 = index2 / filterHeight;

            uint k = index3 % depth;
            uint index4 = index3 / depth;

            uint ci = index4 % convolutionCount;
            uint i = index4 / convolutionCount;

            uint offsetX = cx[ci];
            uint offsetY = cy[ci];

            /*printf("index:%i, i:%i(%i), ci:%i(%i), k:%i(%i), x:%i(%i), y:%i(%i), cx:%i=%i, cy:%i=%i\n", index,
                i, count,
                ci, convolutionCount,
                k, depth,
                x, filterWidth,
                y, filterHeight,
                offsetX, (uint)cx[ci],
                offsetY, (uint)cy[ci]
            );*/

            uint filterOffset = k * filterWidth * filterHeight;
            uint filterIndex = filterOffset + (x * filterHeight + y);

            float* outputPtr = b + (outputRows * outputColumns * i);
            const float* inputPtr = a + (rows * columns * depth * i) + (rows * columns * k);
            outputPtr[filterIndex * outputRows + ci] = inputPtr[(offsetX + x) * rows + (offsetY + y)];
        }
    }

    __global__ void TensorReverseIm2Col(
        uint size, 
        const float* __restrict a, 
        const float* __restrict filters, 
        float* __restrict b, 
        const float* __restrict cx, 
        const float* __restrict cy, 
        uint rows, 
        uint columns, 
        uint depth, 
        uint count,
        uint convolutionCount,  
        uint filterWidth, 
        uint filterHeight, 
        uint xStride,
		uint yStride,
        uint outputRows,
        uint outputColumns,
        uint outputDepth
    ) {
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            uint z = index % outputDepth;
            uint index2 = index / outputDepth;

            uint x = index2 % filterWidth;
            uint index3 = index2 / filterWidth;

            uint y = index3 % filterHeight;
            uint index4 = index3 / filterHeight;

            uint ci = index4 % convolutionCount;
            uint index5 = index4 / convolutionCount;

            uint k = index5 % depth;
            uint i = index5 / depth;

            uint offsetX = cx[ci];
            uint offsetY = cy[ci];

            /*printf("index:%i di:%i(%i) ci:%i(%i) k:%i(%i) x:%i(%i) y:%i(%i) z:%i(%i) cx:%i cy:%i\n", index,
                i, count,
                ci, convolutionCount, 
                k, depth, 
                x, filterWidth, 
                y, filterHeight, 
                z, outputDepth, 
                offsetX, offsetY
            );*/

            const float* slice = a + (i * rows * columns * depth) + (k * rows * columns);
            const float* filter = filters + (k * outputDepth * filterWidth * filterHeight) + (z * filterWidth * filterHeight);
            float* output = b + (i * outputRows * outputColumns * outputDepth) + (z * outputRows * outputColumns);

            // rows/columns are the POOLED gradient dimensions (host passes the
            // pooled tensor's shape); outputRows/outputColumns are the input
            // dimensions. errorX/errorY are pooled coordinates, hence the
            // < columns / < rows guards and the rows stride for slice.
            uint errorX = offsetX / xStride;
            uint errorY = offsetY / yStride;
            // PRECONDITION: b must be zero-initialized (host allocates with
            // setToZero: true) because this accumulates with atomicAdd.
            if(errorX < columns && errorY < rows) {
                float error = slice[errorX * rows + errorY];

                uint filterIndex = (filterWidth-x-1) * filterHeight + (filterHeight-y-1);
                uint outputIndex = (offsetX+x) * outputRows + (offsetY+y);
                float val = filter[filterIndex] * error;

                atomicAdd(output + outputIndex, val);
            }
        }
    }

	__global__ void SoftmaxDerivative(const float* __restrict a, float* __restrict b, uint size, uint ai)
	{
        for (uint i = blockDim.x * blockIdx.x + threadIdx.x; i < size; i += blockDim.x * gridDim.x) {
            for (uint j = blockDim.y * blockIdx.y + threadIdx.y; j < size; j += blockDim.y * gridDim.y) {
                uint index = j * size + i;
			    if(i == j)
				    b[index] = a[i * ai] * (1.0f - a[i * ai]);
			    else
				    b[index] = -a[i * ai] * a[j * ai];
            }
        }
	}

	__global__ void TensorMaxPool(
        uint size, 
        const float* __restrict a, 
        float* __restrict b, 
        float* __restrict indexOffset,
        const float* __restrict cx, 
        const float* __restrict cy,
        uint convolutionCount,
        uint rows, 
        uint columns, 
        uint depth, 
        uint count, 
        uint outputRows, 
        uint outputColumns, 
        uint filterWidth, 
        uint filterHeight, 
        uint xStride,
		uint yStride,
        uint saveIndices
    ) {
		for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            uint ci = index % convolutionCount;
            uint index2 = index / convolutionCount;

            uint k = index2 % depth;
            uint z = index2 / depth;

            uint aX = cx[ci];
			uint aY = cy[ci];
            uint bX = aX / xStride;
            uint bY = aY / yStride;

            /*printf("index:%i k:%i(%i) z:%i(%i) ax:%i ay:%i bx:%i by:%i\n", index,
                k, depth, 
                z, count,
                aX, aY,
                bX, bY
            );*/

            uint targetOffset = (z * outputRows * outputColumns * depth) + (k * outputRows * outputColumns);
            const float* source = a + (z * rows * columns * depth) + (k * rows * columns);
            float* target = b + targetOffset;

            // maxVal is a placeholder; the first iteration always wins because
            // bestOffset starts at -1, so the initial value is never actually
            // compared against a real element.
            float maxVal = 0;
         int bestOffset = -1;
	        uint offset = 0;
	                
	        for (uint x = 0; x < filterWidth; x++) {
		        for (uint y = 0; y < filterHeight; y++) {
			        float val = source[(aX + x) * rows + (aY + y)];
                    bool isGreater = (bestOffset < 0 || val > maxVal);
			        if (isGreater) {
				        bestOffset = offset;
				        maxVal = val;
			        }
                    //printf("index:%i, x:%i, y:%i val:%f max:%f offset:%i is-greater:%i\n", index, x, y, val, maxVal, bestOffset, isGreater ? 1 : 0);
					++offset;
		        }
	        }

            //printf("\tindex:%i i:%i j:%i val:%f\n", index, i, j, maxVal);
            if(saveIndices) {
                float* indices = indexOffset + targetOffset;
                indices[bX * outputRows + bY] = bestOffset;
            }
            target[bX * outputRows + bY] = maxVal;
        }
	}

	__global__ void TensorReverseMaxPool(
        uint size, 
        const float* __restrict a,
        const float* __restrict indices,
        float* __restrict b, 
        uint rows,
        uint columns,
        uint depth,
        uint count,
        uint outputRows,
        uint outputColumns,
        uint filterWidth,
        uint filterHeight,
        uint xStride,
		uint yStride
    ) {
        for (uint index = blockDim.x * blockIdx.x + threadIdx.x; index < size; index += blockDim.x * gridDim.x) {
            uint i = index % rows;
            uint index2 = index / rows;

            uint j = index2 % columns;
            uint index3 = index2 / columns;

            uint k = index3 % depth;
            uint z = index3 / depth;

            uint sourceOffset = (z * rows * columns * depth) + (k * rows * columns);
            const float* source = a + sourceOffset;
            const float* indexPtr = indices + sourceOffset;
            float* target = b + (z * outputRows * outputColumns * depth) + (k * outputRows * outputColumns);
            uint sourceIndex = j * rows + i;
            float val = source[sourceIndex];
            int offset = indexPtr[sourceIndex];

            if(offset < 0)
                offset = 0;

            uint targetX = j * xStride + (offset / filterHeight);
            uint targetY = i * yStride + (offset % filterHeight);

            /*printf("index:%i s:%i i:%i(%i) j:%i(%i) k:%i(%i) z:%i(%i) val:%f offset:%i tx:%i ty:%i\n", 
                index, xStride, yStride
                i, outputRows,
                j, outputColumns, 
                k, depth, 
                z, count,
                val, offset,
                targetX, targetY
            );*/

            // PRECONDITION: b must be zero-initialized (host allocates with
            // setToZero: true). Overlapping windows scatter into the same output
            // cell, so this must accumulate, not overwrite.
            atomicAdd(target + targetX * outputRows + targetY, val);
        }
	}

    __global__ void CalculateMultiDistances(
        const float** __restrict a,
        const float** __restrict b,
        float* __restrict c,
        uint rows,
        uint columns,
        uint size,
        uint distanceMetric
    ) {
        // Only metrics 0 (Euclidean, squared) and 2 (Manhattan) are implemented
        // here; Cosine and 3+ are handled by dedicated kernels. Bail out rather
        // than atomicAdd-ing zeros into a valid-looking result.
        if (distanceMetric != 0 && distanceMetric != 2)
            return;
        for (uint i = blockDim.x * blockIdx.x + threadIdx.x; i < size; i += blockDim.x * gridDim.x) {
            for (uint j = blockDim.y * blockIdx.y + threadIdx.y; j < columns; j += blockDim.y * gridDim.y) {
                for (uint k = blockDim.z * blockIdx.z + threadIdx.z; k < rows; k += blockDim.z * gridDim.z) {
                    float aVal = a[j][i];
                    float bVal = b[k][i];
                    float output = 0;

                    if(distanceMetric == 0) { // euclidean
                        float diff = aVal - bVal;
                        output = diff * diff;
                    }else { // manhattan
                        output = fabsf(aVal - bVal);
                    }
                    // PRECONDITION: c must be zero-initialized before launch.
                    float* outputPtr = c + (j * rows + k);
                    atomicAdd(outputPtr, output);
                }
            }
        }
	}

    __global__ void CalculateDistances(
        const float* __restrict a,
        const float** __restrict b,
        float* __restrict c,
        uint numVectors,
        uint size,
        uint distanceMetric
    ) {
        // Only metrics 0 (Euclidean, squared) and 2 (Manhattan) are implemented
        // here; Cosine and 3+ are handled by dedicated kernels. Bail out rather
        // than atomicAdd-ing zeros into a valid-looking result.
        if (distanceMetric != 0 && distanceMetric != 2)
            return;
        for (uint i = blockDim.x * blockIdx.x + threadIdx.x; i < size; i += blockDim.x * gridDim.x) {
            for (uint j = blockDim.y * blockIdx.y + threadIdx.y; j < numVectors; j += blockDim.y * gridDim.y) {
                float aVal = a[i];
                float bVal = b[j][i];
                float output = 0;

                if(distanceMetric == 0) { // euclidean
                    float diff = aVal - bVal;
                    output = diff * diff;
                }else { // manhattan
                    output = fabsf(aVal - bVal);
                }
                // PRECONDITION: c must be zero-initialized before launch.
                atomicAdd(c + j, output);
            }
        }
	}

	// PRECONDITION: aa/ab/bb must be zero-initialized before launch (atomicAdd).
	__global__ void CosineMultiDistance(
		const float** __restrict a, 
		const float** __restrict b, 
		float* __restrict aa, 
		float* __restrict ab, 
		float* __restrict bb, 
		uint rows,
        uint columns,
        uint size
	) {
        for (uint i = blockDim.x * blockIdx.x + threadIdx.x; i < size; i += blockDim.x * gridDim.x) {
            for (uint j = blockDim.y * blockIdx.y + threadIdx.y; j < columns; j += blockDim.y * gridDim.y) {
                for (uint k = blockDim.z * blockIdx.z + threadIdx.z; k < rows; k += blockDim.z * gridDim.z) {
					float aVal = a[j][i];
					float bVal = b[k][i];
					uint offset = j * rows + k;
					atomicAdd(aa + offset, aVal * aVal);
					atomicAdd(ab + offset, aVal * bVal);
					atomicAdd(bb + offset, bVal * bVal);
				}
            }
        }
	}

    // PRECONDITION: aa/ab/bb must be zero-initialized before launch (atomicAdd).
    __global__ void CosineDistances(
		const float* __restrict a, 
		const float** __restrict b, 
		float* __restrict aa, 
		float* __restrict ab, 
		float* __restrict bb, 
		uint numVectors,
        uint size
	) {
        for (uint i = blockDim.x * blockIdx.x + threadIdx.x; i < size; i += blockDim.x * gridDim.x) {
            for (uint j = blockDim.y * blockIdx.y + threadIdx.y; j < numVectors; j += blockDim.y * gridDim.y) {
				float aVal = a[i];
				float bVal = b[j][i];
				atomicAdd(aa + j, aVal * aVal);
				atomicAdd(ab + j, aVal * bVal);
				atomicAdd(bb + j, bVal * bVal);
            }
        }
	}

    // CONTRACT: must be launched with blockDim.x == N (1024). See FindMinAndMax.
    __global__ void SumValues(const float* __restrict a, uint count, float* __restrict sum, uint ai)
 {
  uint tidX = threadIdx.x;
		uint blockX = blockIdx.x;
		uint index = blockDim.x * blockX + tidX;

		// read block into shared memory; OOB lanes contribute 0 to the sum
		__shared__ float block[N];
		block[tidX] = (index < count) ? a[index * ai] : 0.0f;
		__syncthreads();

		// Warp-shuffle reduction (previous tid-0 serial loop over N was latency-bound).
		__shared__ float warpSum[32];
		float total = block[tidX];
		for (uint offset = 16; offset > 0; offset >>= 1)
			total += __shfl_down_sync(0xffffffffu, total, offset);
		if ((tidX & 31) == 0)
			warpSum[tidX >> 5] = total;
		__syncthreads();
		if (tidX == 0) {
			uint remaining = (blockX * (uint)N < count) ? count - blockX * (uint)N : 0;
			if (remaining == 0) {
				sum[blockX] = 0.0f; // grid overshoot: no contribution
			} else {
				float sumTotal = 0.0f;
				for (uint w = 0; w < 32; w++)
					sumTotal += warpSum[w];
				sum[blockX] = sumTotal;
			}
		}
	}
}