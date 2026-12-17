using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using BenchmarkDotNet.Attributes;
using BrightData;
using BrightData.LinearAlgebra;
using CommunityToolkit.HighPerformance.Buffers;

#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.

namespace Benchmarks
{
    /// <summary>
    /// Benchmarks the current (AVX2 + FMA microkernel) matrix multiplication against the previous
    /// (generic tiled dot product) implementation, operating on identical column-major-compatible
    /// layouts (row vectors contiguous) exactly as <c>MultiplyWithThisTransposed</c> feeds them.
    /// </summary>
    public unsafe class MatrixMultiplyBenchmarks
    {
        [Params(256, 512, 1024, 2048)]
        public int Size { get; set; }

        const int Pad = 8; // T10: padded leading-dimension skew (floats)

        float* _a, _aCol, _b, _retOld, _retNew, _aPad, _retPad;
        IMatrix<float> _m, _n;
        IVector<float> _v;
        IReadOnlyNumericSegment<float> _bias;
        IMatrix<float> _bc;
        LinearAlgebraProvider<float> _lap;

        // T6: double full-API multiply (AVX2+Fma double AXPY instantiation below the threshold)
        IMatrix<double> _md, _nd;
        LinearAlgebraProvider<double> _lapD;

        [GlobalSetup]
        public void GlobalSetup()
        {
            _a = Allocated(Size);
            _aCol = Allocated(Size);
            _b = Allocated(Size);
            _retOld = Allocated(Size);
            _retNew = Allocated(Size);
            _aPad = (float*)NativeMemory.AlignedAlloc((nuint)((Size + Pad) * Size * sizeof(float)), 32);
            _retPad = (float*)NativeMemory.AlignedAlloc((nuint)((Size + Pad) * Size * sizeof(float)), 32);
            for (var i = 0L; i < (long)(Size + Pad) * Size; i++) { _aPad[i] = 0f; _retPad[i] = 0f; }

            // deterministic small values so dot products stay well within float range
            var size = (long)Size;
            for (var i = 0; i < size * size; i++) {
                _a[i] = ((i % 16) * 0.0625f) - 0.4f;
                _b[i] = (((i * 7) % 16) * 0.0625f) - 0.4f;
            }

            // _aCol is `this` in its natural column-major layout (what the AXPY kernel consumes,
            // no transpose): _aCol[k * M + i] = _m[i, k] = _a[i * K + k] (square: M = K = Size)
            for (var i = 0L; i < size; i++)
                for (var k = 0L; k < size; k++)
                    _aCol[k * size + i] = _a[i * size + k];

            _lap = new LinearAlgebraProvider<float>(new BrightDataContext());
            _m = _lap.CreateMatrix((uint)Size, (uint)Size, (x, y) => _a[(long)x + y * Size]);
            _n = _lap.CreateMatrix((uint)Size, (uint)Size, (x, y) => _b[(long)x + y * Size]);
            _v = _lap.CreateVector((uint)Size, i => _b[i]);
            _bias = _lap.CreateVector((uint)Size, i => ((i % 7) - 3) * 0.25f).Segment;
            _bc = _lap.CreateMatrix((uint)Size, (uint)Size, (x, y) => _a[(long)x + y * Size]);

            _lapD = new LinearAlgebraProvider<double>(new BrightDataContext());
            _md = _lapD.CreateMatrix((uint)Size, (uint)Size, (x, y) => _a[(long)x + y * Size]);
            _nd = _lapD.CreateMatrix((uint)Size, (uint)Size, (x, y) => _b[(long)x + y * Size]);

            // spike orientation check: the AXPY kernel reads _aCol directly (no transpose) and must
            // produce the same C as the existing dot kernel reading the row-major (transposed) _a.
            MatrixMultiplyFloat(_a, _b, Size, Size, Size, _retOld);
            AxpyMultiply(_aCol, _b, Size, Size, Size, _retNew);
            var maxDiff = 0f;
            for (var i = 0L; i < size * size; i++) {
                var d = Math.Abs(_retOld[i] - _retNew[i]);
                if (d > maxDiff) maxDiff = d;
            }
            Console.WriteLine($"[MatrixMultiplyBenchmarks] Size={Size}: AXPY vs NewFmaAvx2 max abs diff = {maxDiff:E3} {(maxDiff < 1e-3f ? "OK" : "MISMATCH!!!")}");
        }

        [GlobalCleanup]
        public void GlobalCleanup()
        {
            NativeMemory.AlignedFree(_a);
            NativeMemory.AlignedFree(_aCol);
            NativeMemory.AlignedFree(_b);
            NativeMemory.AlignedFree(_retOld);
            NativeMemory.AlignedFree(_retNew);
            NativeMemory.AlignedFree(_aPad);
            NativeMemory.AlignedFree(_retPad);
            _m?.Dispose();
            _n?.Dispose();
            _v?.Dispose();
            _bias.Dispose();
            _bc?.Dispose();
            _md?.Dispose();
            _nd?.Dispose();
            _lapD?.Dispose();
        }

        static unsafe float* Allocated(int size)
        {
            var ptr = (float*)NativeMemory.AlignedAlloc((nuint)(size * size * sizeof(float)), 32);
            // zero it so the kernels start from a deterministic state
            for (var i = 0; i < size * size; i++) ptr[i] = 0f;
            return ptr;
        }

        /// <summary>
        /// The previous approach: generic tiled dot product (MatrixMultiplyTiled3 specialised to float)
        /// </summary>
        [Benchmark(Baseline = true)]
        public double OldGenericTiled()
        {
            MatrixMultiplyTiled3(_a, _b, Size, (uint)Size, (uint)Size, _retOld);
            return Checksum(_retOld);
        }

        /// <summary>
        /// The new approach: AVX2 + FMA 4x16 microkernel (MatrixMultiplyFloat)
        /// </summary>
        [Benchmark]
        public double NewFmaAvx2()
        {
            if (Avx2.IsSupported && Fma.IsSupported)
                MatrixMultiplyFloat(_a, _b, Size, Size, Size, _retNew);
            else
                MatrixMultiplyTiled3(_a, _b, Size, (uint)Size, (uint)Size, _retNew);
            return Checksum(_retNew);
        }

        /// <summary>
        /// End-to-end multiply through the public API (includes transpose + allocation), new approach
        /// </summary>
        [Benchmark]
        public double NewFullMultiply()
        {
            using var ret = _m.Multiply(_n);
            return ret[0, 0] + ret[1, 1] + ret[2, 2];
        }

        /// <summary>
        /// Phase 2 (T3): GEMV — matrix x single vector through the public API (N == 1 fast path,
        /// transpose-free at every size). Compared against NewFullMultiply's full 2-D path.
        /// </summary>
        [Benchmark]
        public double Gemv()
        {
            using var ret = _m.Multiply(_v);
            return ret[0] + ret[1] + ret[2];
        }

        /// <summary>
        /// Phase 2 (T6): full-API `double` multiply — exercises the AVX2+Fma double AXPY
        /// instantiation below the hybrid dispatch threshold (and the transpose + dot path above it).
        /// </summary>
        [Benchmark]
        public double NewFullMultiplyDouble()
        {
            using var ret = _md.Multiply(_nd);
            return ret[0, 0] + ret[1, 1] + ret[2, 2];
        }

        /// <summary>
        /// Phase 3 (T7) baseline: full-API multiply then a separate row broadcast for the bias.
        /// </summary>
        [Benchmark]
        public double MultiplyPlusBias()
        {
            using var ret = _m.Multiply(_n);
            ret.AddToEachRow(_bias);
            return ret[0, 0] + ret[1, 1] + ret[2, 2];
        }

        /// <summary>
        /// Phase 3 (T7): fused bias epilogue — bias folded into the AXPY column stores.
        /// </summary>
        [Benchmark]
        public double MultiplyWithBias()
        {
            using var ret = _m.MultiplyWithBias(_n, _bias);
            return ret[0, 0] + ret[1, 1] + ret[2, 2];
        }

        /// <summary>
        /// Phase 3 (T8): vectorised row broadcast alone on a matrix (in place; values grow but
        /// the cost is value-independent). Compares against the pre-T8 MapIndexedInPlace lowering
        /// via the same op on a fresh clone-free matrix each call is not needed for timing.
        /// </summary>
        [Benchmark]
        public double AddToEachRow()
        {
            _bc.AddToEachRow(_bias);
            return _bc[0, 0] + _bc[1, 1] + _bc[2, 2];
        }

        /// <summary>
        /// T2 spike: AXPY (rank-1) kernel reading `this` in its natural column-major layout
        /// (no transpose, no scratch copy). Compares against NewFmaAvx2 (kernel only, but note
        /// that the full-API cost today additionally includes the transpose + alloc).
        /// </summary>
        [Benchmark]
        public double AxpyNoTranspose()
        {
            if (Avx2.IsSupported && Fma.IsSupported)
                AxpyMultiply(_aCol, _b, Size, Size, Size, _retNew);
            else
                MatrixMultiplyTiled3(_a, _b, Size, (uint)Size, (uint)Size, _retNew);
            return Checksum(_retNew);
        }

        /// <summary>
        /// T10 spike: pack `this` (column-major, stride M) into a padded buffer (lda = M + Pad)
        /// and run the AXPY kernel with the padded stride for both `a` reads and `ret` writes.
        /// Breaks the power-of-two column aliasing (T10 hypothesis) at the cost of one copy.
        /// </summary>
        [Benchmark]
        public double AxpyPacked()
        {
            var lda = Size + Pad;
            // pack a (column-major M×K -> lda×K)
            for (var k = 0; k < Size; k++)
                NativeMemory.Copy(_aCol + (long)k * Size, _aPad + (long)k * lda, (nuint)(Size * sizeof(float)));
            AxpyMultiplyPacked(_aPad, lda, _b, _retPad, lda, Size, Size, Size);
            var sum = 0.0;
            for (var i = 0; i < 32; i++)
                sum += _retPad[i];
            return sum;
        }

        /// <summary>
        /// T10 spike variant: pad only `a` (packed, lda = M + Pad) while `ret` keeps the exact
        /// M stride (no copy-back needed in production). Isolates the a-column aliasing win
        /// from the ret-write aliasing win.
        /// </summary>
        [Benchmark]
        public double AxpyPackedAOnly()
        {
            var lda = Size + Pad;
            for (var k = 0; k < Size; k++)
                NativeMemory.Copy(_aCol + (long)k * Size, _aPad + (long)k * lda, (nuint)(Size * sizeof(float)));
            AxpyMultiplyPacked(_aPad, lda, _b, _retNew, Size, Size, Size, Size);
            return Checksum(_retNew);
        }

        [IterationSetup]
        public void Reset()
        {
            NativeMemory.Clear(_retOld, (nuint)(Size * Size * sizeof(float)));
            NativeMemory.Clear(_retNew, (nuint)(Size * Size * sizeof(float)));
            NativeMemory.Clear(_retPad, (nuint)((Size + Pad) * Size * sizeof(float)));
        }

        static double Checksum(float* data)
        {
            var sum = 0.0;
            for (var i = 0; i < 32; i++)
                sum += data[i];
            return sum;
        }

        // ====== The OLD approach: generic tiled dot product (float specialisation of MatrixMultiplyTiled3) ======

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void MatrixMultiplyTiled3(float* a, float* b, int size, uint rows, uint cols, float* ret)
        {
            const int L1BlockSize = 32;
            const int L2BlockSize = 64;
            var vectorSize = Vector<float>.Count;
            var numVectors = size / vectorSize;
            var ceiling = numVectors * vectorSize;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            void MultiplyBlock(uint rowStart, uint colStart, uint rowEnd, uint colEnd)
            {
                for (var i = rowStart; i < rowEnd; i += L1BlockSize) {
                    for (var j = colStart; j < colEnd; j += L1BlockSize) {
                        for (uint ii = i, iLen = Math.Min(i + L1BlockSize, rows); ii < iLen; ii++) {
                            var xPtr = &a[ii * size];
                            for (uint jj = j, jLen = Math.Min(j + L1BlockSize, cols); jj < jLen; jj++) {
                                var yPtr = &b[jj * size];
                                var vSum = Vector<float>.Zero;
                                for (var z = 0; z < numVectors; z++)
                                    vSum += Vector.Load(xPtr + z * vectorSize) * Vector.Load(yPtr + z * vectorSize);

                                var sum = Vector.Dot(vSum, Vector<float>.One);
                                for (var z = ceiling; z < size; z++)
                                    sum += xPtr[z] * yPtr[z];
                                ret[jj * rows + ii] = sum;
                            }
                        }
                    }
                }
            }

            if (rows * cols >= Consts.MinimumSizeForParallel) {
                Parallel.For(0, (int)Math.Ceiling((double)rows / L2BlockSize), rowTile =>
                {
                    var rowStart = (uint)rowTile * L2BlockSize;
                    var rowEnd = rowStart + L2BlockSize;
                    for (var colTile = 0U; colTile < cols; colTile += L2BlockSize)
                        MultiplyBlock(rowStart, colTile, rowEnd, colTile + L2BlockSize);
                });
            }
            else {
                for (var rowTile = 0U; rowTile < rows; rowTile += L2BlockSize)
                    for (var colTile = 0U; colTile < cols; colTile += L2BlockSize)
                        MultiplyBlock(rowTile, colTile, rowTile + L2BlockSize, colTile + L2BlockSize);
            }
        }

        // ====== The NEW approach: AVX2 + FMA microkernel (verbatim from MutableMatrix.MatrixMultiplyFloat) ======

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        static unsafe void MatrixMultiplyFloat(float* a, float* b, int K, int M, int N, float* ret)
        {
            const int BLOCK_SIZE = 64;

            Parallel.For(0, (int)Math.Ceiling((double)N / BLOCK_SIZE), jBlockIndex =>
            {
                var jjStart = jBlockIndex * BLOCK_SIZE;
                var jjEnd = Math.Min(jjStart + BLOCK_SIZE, N);
                for (int iiStart = 0; iiStart < M; iiStart += BLOCK_SIZE) {
                    int iiEnd = Math.Min(iiStart + BLOCK_SIZE, M);
                    ProcessBlock(a, b, ret, K, M, iiStart, iiEnd, jjStart, jjEnd);
                }
            });

            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
            static unsafe void ProcessBlock(float* a, float* b, float* ret, int K, int strideRet, int iStart, int iEnd, int jStart, int jEnd)
            {
                for (var jj = jStart; jj < jEnd; jj++) {
                    var ptrB = b + (long)jj * K;
                    var ii = iStart;

                    for (; ii < iEnd - 3; ii += 4) {
                        var ptrA0 = a + (long)ii * K;
                        var ptrA1 = a + (long)(ii + 1) * K;
                        var ptrA2 = a + (long)(ii + 2) * K;
                        var ptrA3 = a + (long)(ii + 3) * K;

                        var sum0 = Vector256<float>.Zero;
                        var sum1 = Vector256<float>.Zero;
                        var sum2 = Vector256<float>.Zero;
                        var sum3 = Vector256<float>.Zero;

                        var k = 0;
                        var kLimit = K - 15;
                        for (; k < kLimit; k += 16) {
                            var bVec1 = Avx.LoadVector256(ptrB + k);
                            var bVec2 = Avx.LoadVector256(ptrB + k + 8);

                            sum0 = Fma.MultiplyAdd(Avx.LoadVector256(ptrA0 + k), bVec1, sum0);
                            sum0 = Fma.MultiplyAdd(Avx.LoadVector256(ptrA0 + k + 8), bVec2, sum0);
                            sum1 = Fma.MultiplyAdd(Avx.LoadVector256(ptrA1 + k), bVec1, sum1);
                            sum1 = Fma.MultiplyAdd(Avx.LoadVector256(ptrA1 + k + 8), bVec2, sum1);
                            sum2 = Fma.MultiplyAdd(Avx.LoadVector256(ptrA2 + k), bVec1, sum2);
                            sum2 = Fma.MultiplyAdd(Avx.LoadVector256(ptrA2 + k + 8), bVec2, sum2);
                            sum3 = Fma.MultiplyAdd(Avx.LoadVector256(ptrA3 + k), bVec1, sum3);
                            sum3 = Fma.MultiplyAdd(Avx.LoadVector256(ptrA3 + k + 8), bVec2, sum3);
                        }
                        var s0 = HorizontalAdd(sum0);
                        var s1 = HorizontalAdd(sum1);
                        var s2 = HorizontalAdd(sum2);
                        var s3 = HorizontalAdd(sum3);

                        for (; k < K; k++) {
                            var bVal = ptrB[k];
                            s0 += ptrA0[k] * bVal;
                            s1 += ptrA1[k] * bVal;
                            s2 += ptrA2[k] * bVal;
                            s3 += ptrA3[k] * bVal;
                        }

                        var baseIdx = (long)jj * strideRet + ii;
                        ret[baseIdx] = s0;
                        ret[baseIdx + 1] = s1;
                        ret[baseIdx + 2] = s2;
                        ret[baseIdx + 3] = s3;
                    }

                    for (; ii < iEnd; ii++) {
                        var ptrA = a + (long)ii * K;
                        var vSum = Vector256<float>.Zero;
                        var k = 0;
                        for (; k <= K - 8; k += 8)
                            vSum = Fma.MultiplyAdd(Avx.LoadVector256(ptrA + k), Avx.LoadVector256(ptrB + k), vSum);

                        var sum = HorizontalAdd(vSum);
                        for (; k < K; k++)
                            sum += ptrA[k] * ptrB[k];
                        ret[(long)jj * strideRet + ii] = sum;
                    }
                }
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static float HorizontalAdd(Vector256<float> v)
            {
                var vLow = v.GetLower();
                var vHigh = Avx.ExtractVector128(v, 1);
                var v128 = Sse.Add(vLow, vHigh);
                v128 = Sse3.HorizontalAdd(v128, v128);
                v128 = Sse3.HorizontalAdd(v128, v128);
                return v128.ToScalar();
            }
        }

        // ====== T2 spike: AXPY (rank-1) kernel — reads `this` column-major, NO transpose ======
        //
        // a   : `this` in its natural column-major layout — column k is the contiguous run a[k*M .. k*M+M)
        //       (a[k*M + i] == this[i, k])
        // b   : `other` column-major — column j is the contiguous run b[j*K .. j*K+K) (b[j*K + k] == other[k, j])
        // ret : column-major M x N — ret[j*M + i] = sum_k this[i,k] * other[k,j]
        //
        // Register-blocked microkernel: MR=16 rows x NB=8 output columns = 16 ymm accumulators
        // (2 row-vectors x 8 cols). k-loop streams MR/vSize a-vectors (contiguous) and broadcasts
        // the NB b scalars — each a-vector tile is reused across 8 columns, each b scalar across
        // MR rows. Tiles are i-major so the b-panel and a-panel stay cache resident per tile.

        /// <summary>
        /// T10 spike: the AXPY microkernel with separate strides for a-columns (lda) and
        /// ret-columns (ldaRet) — identical maths to <see cref="AxpyMultiply"/>, addressing only.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        static void AxpyMultiplyPacked(float* a, int lda, float* b, float* ret, int ldaRet, int K, int M, int N)
        {
            const int NB = 8;
            const int MBLK = 64;

            Parallel.For(0, (M + MBLK - 1) / MBLK, ip => {
                var iPanel = ip * MBLK;
                var iPanelEnd = Math.Min(iPanel + MBLK, M);
                var nFull = N - (N % NB);
                var iAlignedEnd = iPanel + ((iPanelEnd - iPanel) / 8) * 8;

                for (var jStart = 0; jStart < nFull; jStart += NB) {
                    for (var i0 = iPanel; i0 < iAlignedEnd; i0 += 8) {
                        var acc0 = Vector256<float>.Zero;
                        var acc1 = Vector256<float>.Zero;
                        var acc2 = Vector256<float>.Zero;
                        var acc3 = Vector256<float>.Zero;
                        var acc4 = Vector256<float>.Zero;
                        var acc5 = Vector256<float>.Zero;
                        var acc6 = Vector256<float>.Zero;
                        var acc7 = Vector256<float>.Zero;
                        var pb0 = b + (long)jStart * K;
                        for (var k = 0; k < K; k++) {
                            var aVec = Avx.LoadVector256(a + (long)k * lda + i0);
                            var p = pb0 + k;
                            acc0 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p), aVec, acc0);
                            acc1 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + K), aVec, acc1);
                            acc2 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 2L * K), aVec, acc2);
                            acc3 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 3L * K), aVec, acc3);
                            acc4 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 4L * K), aVec, acc4);
                            acc5 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 5L * K), aVec, acc5);
                            acc6 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 6L * K), aVec, acc6);
                            acc7 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 7L * K), aVec, acc7);
                        }
                        var pr = ret + (long)jStart * ldaRet + i0;
                        Avx.Store(pr, acc0);
                        Avx.Store(pr + ldaRet, acc1);
                        Avx.Store(pr + 2L * ldaRet, acc2);
                        Avx.Store(pr + 3L * ldaRet, acc3);
                        Avx.Store(pr + 4L * ldaRet, acc4);
                        Avx.Store(pr + 5L * ldaRet, acc5);
                        Avx.Store(pr + 6L * ldaRet, acc6);
                        Avx.Store(pr + 7L * ldaRet, acc7);
                    }
                }
                for (var j2 = nFull; j2 < N; j2++) {
                    var pb = b + (long)j2 * K;
                    for (var i0 = iPanel; i0 < iAlignedEnd; i0 += 8) {
                        var acc = Vector256<float>.Zero;
                        for (var k = 0; k < K; k++)
                            acc = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(pb + k), Avx.LoadVector256(a + (long)k * lda + i0), acc);
                        Avx.Store(ret + (long)j2 * ldaRet + i0, acc);
                    }
                }
                for (var i = iAlignedEnd; i < iPanelEnd; i++) {
                    for (var j = 0; j < N; j++) {
                        var pb = b + (long)j * K;
                        var sum = 0f;
                        for (var k = 0; k < K; k++)
                            sum += a[(long)k * lda + i] * pb[k];
                        ret[(long)j * ldaRet + i] = sum;
                    }
                }
            });
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        static void AxpyMultiply(float* a, float* b, int K, int M, int N, float* ret)
        {
            const int NB = 8;    // output columns accumulated in ymm registers per micro-tile
            const int MBLK = 64; // row panel: keeps the a panel L2-resident across the j-tile loop

            Parallel.For(0, (M + MBLK - 1) / MBLK, ip => {
                var iPanel = ip * MBLK;
                var iPanelEnd = Math.Min(iPanel + MBLK, M);
                var nFull = N - (N % NB);
                var iAlignedEnd = iPanel + ((iPanelEnd - iPanel) / 8) * 8; // aligned 8-row blocks + scalar tail

                for (var jStart = 0; jStart < nFull; jStart += NB) {
                    // j-outer: the NB-column b tile (NB*K*4 B) stays L2-resident across all i-blocks
                    // of this panel; the a panel (MBLK*K*4 B) stays L2-resident across all j-tiles.
                    for (var i0 = iPanel; i0 < iAlignedEnd; i0 += 8) {
                        var acc0 = Vector256<float>.Zero;
                        var acc1 = Vector256<float>.Zero;
                        var acc2 = Vector256<float>.Zero;
                        var acc3 = Vector256<float>.Zero;
                        var acc4 = Vector256<float>.Zero;
                        var acc5 = Vector256<float>.Zero;
                        var acc6 = Vector256<float>.Zero;
                        var acc7 = Vector256<float>.Zero;
                        var pb0 = b + (long)jStart * K;
                        for (var k = 0; k < K; k++) {
                            var aVec = Avx.LoadVector256(a + (long)k * M + i0);
                            var p = pb0 + k;
                            acc0 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p), aVec, acc0);
                            acc1 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + K), aVec, acc1);
                            acc2 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 2L * K), aVec, acc2);
                            acc3 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 3L * K), aVec, acc3);
                            acc4 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 4L * K), aVec, acc4);
                            acc5 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 5L * K), aVec, acc5);
                            acc6 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 6L * K), aVec, acc6);
                            acc7 = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(p + 7L * K), aVec, acc7);
                        }
                        var pr = ret + (long)jStart * M + i0;
                        Avx.Store(pr, acc0);
                        Avx.Store(pr + M, acc1);
                        Avx.Store(pr + 2L * M, acc2);
                        Avx.Store(pr + 3L * M, acc3);
                        Avx.Store(pr + 4L * M, acc4);
                        Avx.Store(pr + 5L * M, acc5);
                        Avx.Store(pr + 6L * M, acc6);
                        Avx.Store(pr + 7L * M, acc7);

                        // trailing columns (< NB) for this row block: single-column AXPY
                        for (var jStart2 = nFull; jStart2 < N; jStart2++) {
                            var pb = b + (long)jStart2 * K;
                            var pr2 = ret + (long)jStart2 * M + i0;
                            var acc = Vector256<float>.Zero;
                            for (var k = 0; k < K; k++)
                                acc = Fma.MultiplyAdd(Avx.BroadcastScalarToVector256(pb + k), Avx.LoadVector256(a + (long)k * M + i0), acc);
                            Avx.Store(pr2, acc);
                        }
                    }
                }
                // trailing rows (< 8) in this panel: scalar dot products
                for (var i = iAlignedEnd; i < iPanelEnd; i++) {
                    for (var j = 0; j < N; j++) {
                        var pb = b + (long)j * K;
                        var sum = 0f;
                        for (var k = 0; k < K; k++)
                            sum += a[(long)k * M + i] * pb[k];
                        ret[(long)j * M + i] = sum;
                    }
                }
            });
        }
    }
}
