using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using BrightData;
using BrightData.LinearAlgebra.VectorIndexing.Storage;
using BrightData.Types;
using BrightData.Types.Graph;
using BrightData.Types.Graph.Helper;
using Xunit;

namespace BrightData.UnitTests
{
    /// <summary>
    /// Regression tests for the issues found reviewing <c>BrightData/Types/Graph</c>. Each test maps to a
    /// specific fix so the behaviour is locked in.
    /// </summary>
    public class GraphRegressionTests
    {
        sealed class MockDistanceCalculator : ICalculateNodeWeights<float>
        {
            public float GetWeight(uint fromIndex, uint toIndex) => Math.Abs(fromIndex - toIndex);
        }

        static HierarchicalNavigationSmallWorldGraph<GraphNodeIndex, float, FixedSizeSortedAscending8Array<uint, float>, FixedSizeSortedAscending8Array<uint, float>> CreateHnsw(BrightDataContext context, int maxLayers = 4, float ml = 0.1f) =>
            new(context, maxLayers, ml);

        #region Bug 1 - TopologicalSort must not report a false cycle for parallel edges

        [Fact]
        public void TopologicalSort_ParallelEdges_ProducesValidOrder()
        {
            using var graph = new MultiDirectedGraph<int, char>();
            graph.Add(10); // 0
            graph.Add(20); // 1
            graph.Add(30); // 2
            // Two parallel edges 0->1 plus 1->2. This is a DAG; the old in-degree seeding (GetInDegree
            // counts parallel edges, GetConnectedNodes de-dupes) misreported it as cyclic and returned empty.
            graph.AddEdge(0, 1, 'a');
            graph.AddEdge(0, 1, 'b');
            graph.AddEdge(1, 2, 'c');

            var sort = graph.TopologicalSort().ToList();

            Assert.Equal(new uint[] { 0, 1, 2 }, sort);
        }

        [Fact]
        public void TopologicalSort_Cycle_StillReturnsEmpty()
        {
            using var graph = new MultiDirectedGraph<int, char>();
            graph.Add(10);
            graph.Add(20);
            graph.Add(30);
            graph.AddEdge(0, 1, 'a');
            graph.AddEdge(1, 2, 'b');
            graph.AddEdge(2, 0, 'c'); // genuine cycle

            Assert.Empty(graph.TopologicalSort());
        }

        #endregion

        #region Bug 2 - ReadOnlyFixedSizeWeightedGraph.GetHashCode must agree with Equals

        [Fact]
        public void ReadOnlyWeightedGraph_EqualGraphs_HaveEqualHashCodes()
        {
            var graph = new FixedSizeWeightedGraph<GraphNodeIndex, float, FixedSizeSortedAscending8Array<uint, float>>();
            graph.Add(new GraphNodeIndex(1));
            graph.Add(new GraphNodeIndex(2));
            graph.AddNeighbour(0, 1, 0.5f);

            var a = graph.ToReadOnly();
            var b = graph.ToReadOnly();

            Assert.True(a.Equals(b));
            Assert.Equal(a.GetHashCode(), b.GetHashCode());
        }

        [Fact]
        public void ReadOnlyWeightedGraph_UsableAsDictionaryKey()
        {
            var graph = new FixedSizeWeightedGraph<GraphNodeIndex, float, FixedSizeSortedAscending8Array<uint, float>>();
            graph.Add(new GraphNodeIndex(1));
            graph.Add(new GraphNodeIndex(2));
            var key = graph.ToReadOnly();
            var equalButDistinct = graph.ToReadOnly();

            var dict = new Dictionary<ReadOnlyFixedSizeWeightedGraph<GraphNodeIndex, float, FixedSizeSortedAscending8Array<uint, float>>, int>
            {
                [key] = 42
            };

            // An equal-but-distinct instance must resolve to the same entry, which requires matching hash codes.
            Assert.True(dict.TryGetValue(equalButDistinct, out var value));
            Assert.Equal(42, value);
        }

        #endregion

        #region Bug 3 - DFS/BFS must work with sparse node indices

        [Fact]
        public void FixedSizeWeightedGraph_SparseIndex_DepthFirstSearch_VisitsAllReachable()
        {
            var graph = new FixedSizeWeightedGraph<GraphNodeIndex, float, FixedSizeSortedAscending8Array<uint, float>>();
            graph.Add(new GraphNodeIndex(0));
            graph.Add(new GraphNodeIndex(5));  // sparse: Size == 3 but max index == 10
            graph.Add(new GraphNodeIndex(10));
            graph.AddNeighbour(0, 5, 0.5f);
            graph.AddNeighbour(5, 10, 0.5f);

            var dfs = graph.DepthFirstSearch(0).ToList();

            Assert.Contains(0u, dfs);
            Assert.Contains(5u, dfs);
            Assert.Contains(10u, dfs);
        }

        [Fact]
        public void FixedSizeWeightedGraph_SparseIndex_BreadthFirstSearch_VisitsAllReachable()
        {
            var graph = new FixedSizeWeightedGraph<GraphNodeIndex, float, FixedSizeSortedAscending8Array<uint, float>>();
            graph.Add(new GraphNodeIndex(0));
            graph.Add(new GraphNodeIndex(5));
            graph.Add(new GraphNodeIndex(10));
            graph.AddNeighbour(0, 5, 0.5f);
            graph.AddNeighbour(5, 10, 0.5f);

            var bfs = graph.BreadthFirstSearch(0).ToList();

            Assert.Contains(0u, bfs);
            Assert.Contains(5u, bfs);
            Assert.Contains(10u, bfs);
        }

        #endregion

        #region Bug 6 - Build honours AT, connects node 0, and fires onNode for every node

        [Fact]
        public void Build_ProducesValidGraph_AndFiresOnNodeForEachNode()
        {
            using var storage = new InMemoryVectorStorage<float>(vectorSize: 2, capacity: null);
            storage.Add(new float[] { 0, 0 });
            storage.Add(new float[] { 5, 5 });
            storage.Add(new float[] { 10, 0 });
            storage.Add(new float[] { 0, 10 });
            storage.Add(new float[] { 10, 10 });

            var invoked = 0;
            var graph = ReadOnlyFixedSizeWeightedGraph<GraphNodeIndex, float, FixedSizeSortedAscending8Array<uint, float>>
                .Build(storage, DistanceMetric.Euclidean, onNode: _ => invoked++);

            Assert.Equal(5u, graph.Size);
            // onNode must fire once per node so progress reporting is consistent.
            Assert.Equal(5, invoked);
            // Node 0 must not be isolated (the old collector seeded with a default index 0 value rejected
            // neighbour 0 for every node).
            Assert.NotEmpty(graph.GetNeighbours(0).ToArray());
        }

        [Fact]
        public void Build_HonoursLargerArrayType()
        {
            using var storage = new InMemoryVectorStorage<float>(vectorSize: 2, capacity: null);
            // 17 vectors: with a 16-capacity neighbour array every node can reach all 16 others, which a
            // hardcoded 8-capacity collector could not guarantee.
            for (var i = 0; i < 17; i++)
                storage.Add(new float[] { i, i * 2 });

            var graph = ReadOnlyFixedSizeWeightedGraph<GraphNodeIndex, float, FixedSizeSortedAscending16Array<uint, float>>
                .Build(storage, DistanceMetric.Euclidean);

            Assert.Equal(17u, graph.Size);
            // Every node should exceed the old hardcoded 8-neighbour cap when AT is larger.
            Assert.All(Enumerable.Range(0, 17), i =>
                Assert.True(graph.GetNeighbours((uint)i).Length > 8, $"node {i} should exceed the hardcoded 8-neighbour cap when AT is larger"));
        }

        #endregion

        #region Bug 7 / Bug 8 - HNSW constructor validation and sparse-index traversal

        [Fact]
        public void Hnsw_Constructor_RejectsNonPositiveMaxLayers()
        {
            using var context = new BrightDataContext(null, 42);
            Assert.Throws<ArgumentOutOfRangeException>(() => CreateHnsw(context, maxLayers: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => CreateHnsw(context, maxLayers: -1));
        }

        [Fact]
        public void Hnsw_Constructor_RejectsNonPositiveMultiplier()
        {
            using var context = new BrightDataContext(null, 42);
            Assert.Throws<ArgumentOutOfRangeException>(() => CreateHnsw(context, ml: 0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => CreateHnsw(context, ml: -1f));
        }

        [Fact]
        public void Hnsw_SparseIndex_BreadthFirstSearch_DoesNotThrow()
        {
            using var context = new BrightDataContext(null, 42);
            var hnsw = CreateHnsw(context);
            var calculator = new MockDistanceCalculator();
            // Sparse indices well beyond the node count; the visited set must be sized from the highest
            // index, not the node count (which previously indexed out of range and threw).
            for (var i = 0; i < 10; i++)
                hnsw.Add(calculator, new GraphNodeIndex((uint)(1000 + i)));

            var bfs = hnsw.BreadthFirstSearch(1000).ToList();

            Assert.NotEmpty(bfs);
            Assert.All(bfs, n => Assert.InRange((long)n.NeighbourIndex, 1000L, 1009L));
            Assert.Equal(bfs.Select(x => x.NeighbourIndex).Distinct().Count(), bfs.Count);
        }

        [Fact]
        public void Hnsw_MaxSizeArray_WorksAtBufferBoundary()
        {
            using var context = new BrightDataContext(null, 42);
            var hnsw = new HierarchicalNavigationSmallWorldGraph<GraphNodeIndex, float, FixedSizeSortedAscending32Array<uint, float>, FixedSizeSortedAscending32Array<uint, float>>(context, 4, 0.1f);
            var calculator = new MockDistanceCalculator();
            for (var i = 0; i < 50; i++)
                hnsw.Add(calculator, new GraphNodeIndex((uint)i));

            var result = hnsw.KnnSearch(25, calculator);
            Assert.NotEmpty(result.Elements);
            // BFS over the base layer must complete without tripping the neighbour-scratch buffer guard.
            Assert.NotEmpty(hnsw.BreadthFirstSearch(0).ToList());
        }

        #endregion

        #region Bug 9 - LoadFromDisk validates the file

        [Fact]
        public async Task ReadOnlyWeightedGraph_DiskRoundTrip_PreservesGraph()
        {
            var graph = new FixedSizeWeightedGraph<GraphNodeIndex, float, FixedSizeSortedAscending8Array<uint, float>>();
            graph.Add(new GraphNodeIndex(1));
            graph.Add(new GraphNodeIndex(2));
            graph.AddNeighbour(0, 1, 0.5f);
            var original = graph.ToReadOnly();

            var path = Path.GetTempFileName();
            try
            {
                await original.WriteToDisk(path);
                var loaded = await ReadOnlyFixedSizeWeightedGraph<GraphNodeIndex, float, FixedSizeSortedAscending8Array<uint, float>>.LoadFromDisk(path);

                Assert.Equal(original.Size, loaded.Size);
                Assert.True(original.Equals(loaded));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public async Task LoadFromDisk_TruncatedFile_Throws()
        {
            var graph = new FixedSizeWeightedGraph<GraphNodeIndex, float, FixedSizeSortedAscending8Array<uint, float>>();
            graph.Add(new GraphNodeIndex(1));
            graph.Add(new GraphNodeIndex(2));
            var original = graph.ToReadOnly();

            var path = Path.GetTempFileName();
            try
            {
                await original.WriteToDisk(path);
                var bytes = await File.ReadAllBytesAsync(path);
                // Drop the final byte so the length is no longer an exact multiple of the node size.
                File.WriteAllBytes(path, bytes[..^1]);

                await Assert.ThrowsAsync<InvalidDataException>(() =>
                    ReadOnlyFixedSizeWeightedGraph<GraphNodeIndex, float, FixedSizeSortedAscending8Array<uint, float>>.LoadFromDisk(path));
            }
            finally
            {
                File.Delete(path);
            }
        }

        #endregion

        #region Bug 12 - ReadOnlyUndirectedGraph deserialization validates corrupt data

        [Fact]
        public void ReadOnlyUndirectedGraph_MisalignedNodeSection_Throws()
        {
            // GraphNodeIndex is 4 bytes; craft a header whose node section is 5 bytes (not a multiple of 4).
            var data = new byte[21];
            var header = MemoryMarshal.Cast<byte, uint>(data.AsSpan(0, 8));
            header[0] = 8 + 5;   // nodesEnd = 13
            header[1] = 13 + 8;  // edgesEnd = 21

            Assert.Throws<ArgumentException>(() => new ReadOnlyUndirectedGraph<GraphNodeIndex>(data));
        }

        [Fact]
        public void ReadOnlyUndirectedGraph_NodeCountOverflow_Throws()
        {
            // byte nodes are 1 byte each; a node section of 65536 yields nodeCount 65536, whose square
            // (2^32) overflows uint. checked arithmetic must surface that instead of wrapping silently.
            var data = new byte[8 + 65536 + 8];
            var header = MemoryMarshal.Cast<byte, uint>(data.AsSpan(0, 8));
            header[0] = 8 + 65536;     // nodesEnd
            header[1] = 8 + 65536 + 8; // edgesEnd

            Assert.Throws<OverflowException>(() => new ReadOnlyUndirectedGraph<byte>(data));
        }

        #endregion

        #region Bounds validation and Clear semantics

        [Fact]
        public void MultiDirectedGraph_GetInDegree_OutOfRange_Throws()
        {
            using var graph = new MultiDirectedGraph<int, char>();
            graph.Add(10);
            Assert.Throws<ArgumentOutOfRangeException>(() => graph.GetInDegree(5));
        }

        [Fact]
        public void MultiDirectedGraph_GetOutDegree_OutOfRange_Throws()
        {
            using var graph = new MultiDirectedGraph<int, char>();
            graph.Add(10);
            Assert.Throws<ArgumentOutOfRangeException>(() => graph.GetOutDegree(5));
        }

        [Fact]
        public void MultiDirectedGraph_Clear_ResetsNodesAndEdges_AllowsReuse()
        {
            using var graph = new MultiDirectedGraph<int, char>();
            graph.Add(10);
            graph.Add(20);
            graph.AddEdge(0, 1, 'a');
            Assert.Equal(2u, graph.Size);

            graph.Clear();
            Assert.Equal(0u, graph.Size);

            // Reuse after clear: nodes and edges start fresh with no stale state.
            graph.Add(30);
            graph.Add(40);
            Assert.Equal(2u, graph.Size);
            Assert.Equal(0u, graph.GetOutDegree(0));
        }

        #endregion
    }
}