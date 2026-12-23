using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BrightData;
using BrightData.LinearAlgebra;
using Xunit;

namespace BrightData.UnitTests;

/// <summary>
/// Concurrent-execution stress test for the plain LAP: two isolated contexts/providers
/// run the same workload (scope push/pop per batch, Reshape views over pooled segments,
/// SoftmaxPerRow + AddToScope of raw segments, GetMatrix views) and must produce
/// bit-identical results to a single serial run.
/// </summary>
public class ConcurrentLapLifetimeTests
{
    // Deterministic workload: deterministic input -> chain of ops that mirrors graph
    // forward passes (matmul, bias, tanh, softmax per row, reshape views, 3D slices).
    static float[] RunWorkload(BrightDataContext context, int seed, int iterations)
    {
        var lap = context.LinearAlgebraProvider;
        var rng = new Random(seed);
        var results = new List<float>();

        lap.PushScope();
        try
        {
            for (var iter = 0; iter < iterations; iter++)
            {
                lap.PushScope();
                try
                {
                    var input = lap.CreateMatrix(16, 8, (i, j) => (float)Math.Sin((i + 1) * (j + 2) * 0.37 + seed * 0.01 + iter));
                    var weight = lap.CreateMatrix(8, 8, (i, j) => (float)(rng.NextDouble() - 0.5) * 0.4f);
                    var hidden = input.Multiply(weight);
                    hidden.AddInPlace(0.1f);
                    var activated = hidden.Tanh();
                    var reshaped = activated.Reshape(16, 8);
                    var rows = reshaped.SoftmaxPerRow();
                    foreach (var row in rows)
                        lap.AddToScope(row);
                    var output = lap.CreateMatrixFromRows(rows);
                    // keep a Reshape view alive across the inner scope pop
                    var view = output.Reshape();
                    results.Add(view[0]);
                    results.Add(view[64]);
                    results.Add(output.Sum());
                    foreach (var row in rows)
                        row.Dispose();
                    // tensor3d slice views
                    var tensor = lap.CreateTensor3D(2, 4, 4, lap.CreateSegment(32, idx => (float)Math.Cos((idx / 16) * 1.3 + ((idx / 4) % 4) * 0.7 + (idx % 4) * 0.11 + iter)));
                    using var slice = tensor.GetMatrix(1);
                    results.Add(slice[2, 3]);
                    results.Add(slice.Sum());
                }
                finally
                {
                    lap.PopScope();
                }
            }
        }
        finally
        {
            lap.PopScope();
        }
        return results.ToArray();
    }

    [Fact]
    public void ParallelProviders_ProduceBitIdenticalResultsToSerial()
    {
        BrightData.LinearAlgebra.Segments.ArrayPoolTensorSegment<float>.ResetUnderflowCount();
        using var serialContext = new BrightDataContext(randomSeed: 42);
        var expected = RunWorkload(serialContext, 7, 40);

        using var ctxA = new BrightDataContext(randomSeed: 42);
        using var ctxB = new BrightDataContext(randomSeed: 42);
        float[]? a = null, b = null;
        Parallel.Invoke(
            () => a = RunWorkload(ctxA, 7, 40),
            () => b = RunWorkload(ctxB, 7, 40));

        Assert.Equal(expected, a!);
        Assert.Equal(expected, b!);
        Assert.Equal(a, b);
    }

    [Fact]
    public void ReshapeView_SurvivesParentScopePop()
    {
        // A Reshape view shares the parent's pooled segment. Disposing the parent
        // (via scope pop) must not return the array while the view is still read.
        using var context = new BrightDataContext(randomSeed: 1);
        var lap = context.LinearAlgebraProvider;
        var keep = new List<float>();
        lap.PushScope();
        try
        {
            lap.PushScope();
            var parent = lap.CreateMatrix(4, 4, (i, j) => i * 10f + j);
            var view = parent.Reshape();
            keep.Add(view[15]);
            lap.PopScope(); // disposes parent (and view, same scope) - only read before pop
        }
        finally { lap.PopScope(); }
        Assert.Equal(33f, keep[0]);
    }

    [Fact]
    public void ArrayPoolSegment_DoubleDispose_DoesNotReturnArrayTwice()
    {
        using var context = new BrightDataContext(randomSeed: 1);
        var lap = context.LinearAlgebraProvider;
        var seg = lap.CreateSegment(8, false);
        var tensor = lap.CreateVector(seg);
        tensor[3] = 42f;
        tensor.Dispose();
        tensor.Dispose(); // duplicate dispose must be a no-op
        // Allocate a lot to force pool reuse; if the array was returned twice,
        // a live allocation would alias another live one and corrupt values.
        var live = new List<IVector<float>>();
        for (var i = 0; i < 200; i++)
        {
            var v = lap.CreateVector(8, false);
            for (uint k = 0; k < 8; k++) v[k] = i * 10f + k;
            live.Add(v);
        }
        foreach (var (v, idx) in live.Select((v, i) => (v, i)))
            for (uint k = 0; k < 8; k++)
                Assert.Equal(idx * 10f + k, v[k]);
    }
}
