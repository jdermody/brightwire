using BrightData.Types;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace BrightData.Helper.Vectors
{
    /// <summary>
    /// Creates a ball tree for vectors.
    /// 
    /// Note: The underlying KD tree uses Euclidean distance for its splits, so metrics
    /// other than Euclidean may produce suboptimal tree structures (more nodes visited
    /// during search). Ball pruning relies on the triangle inequality, so only metric-space
    /// distances are supported: DistanceMetric.Euclidean, DistanceMetric.Manhattan and
    /// DistanceMetric.Angular. Constructing the tree with any other metric throws
    /// NotSupportedException.
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public class VectorBallTree<T> : IHaveSize, ISupportKnnSearch<T>
        where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        /// <summary>
        /// Node within tree
        /// </summary>
        /// <param name="data"></param>
        /// <param name="node"></param>
        public readonly ref struct ReadOnlyNode(ReadOnlySpan<T> data, VectorKDTree<T>.ReadOnlyNode node)
        {
            readonly ReadOnlySpan<T> _data = data;
            readonly VectorKDTree<T>.ReadOnlyNode _node = node;

            /// <summary>
            /// Vector index
            /// </summary>
            public uint VectorIndex => _node.VectorIndex;

            /// <summary>
            /// Ball radius. Returns zero for leaf nodes (nodes without ball data).
            /// </summary>
            public T Radius => _data.Length > 0 ? _data[0] : T.Zero;

            /// <summary>
            /// Ball centroid. Returns an empty span for leaf nodes (nodes without ball data).
            /// </summary>
            public ReadOnlySpan<T> Centroid => _data.Length > 0 ? _data[1..] : [];

            /// <summary>
            /// Left node index
            /// </summary>
            public uint? LeftNodeIndex => _node.LeftNodeIndex;

            /// <summary>
            /// Right node index
            /// </summary>
            public uint? RightNodeIndex => _node.RightNodeIndex;

            /// <summary>
            /// True if the node has a left branch
            /// </summary>
            public bool HasLeftBranch => _node.HasLeftBranch;

            /// <summary>
            /// True if the node has a right branch
            /// </summary>
            public bool HasRightBranch => _node.HasRightBranch;

            /// <summary>
            /// Deconstructs the node
            /// </summary>
            /// <param name="vectorIndex"></param>
            /// <param name="radius"></param>
            /// <param name="centroid"></param>
            /// <param name="left"></param>
            /// <param name="right"></param>
            public void Deconstruct(out uint vectorIndex, out T radius, out ReadOnlySpan<T> centroid, out uint? left, out uint? right)
            {
                vectorIndex = VectorIndex;
                radius = Radius;
                centroid = Centroid;
                left = LeftNodeIndex;
                right = RightNodeIndex;
            }
        }

        readonly ReadOnlyMemory<T> _vectorBuffer;
        readonly Dictionary<uint, uint> _kdTreeNodeIndexToVectorOffset;
        readonly int _vectorDataSize;

        /// <summary>
        /// Creates a ball tree from a store of vectors.
        /// Note: Only metric-space distances are supported (Euclidean, Manhattan, Angular)
        /// because ball pruning relies on the triangle inequality.
        /// </summary>
        /// <param name="vectors"></param>
        /// <param name="distanceMetric"></param>
        /// <exception cref="NotSupportedException">Thrown when the distance metric does not satisfy the triangle inequality.</exception>
        public VectorBallTree(IReadOnlyVectorStore<T> vectors, DistanceMetric distanceMetric)
            : this(new VectorKDTree<T>(vectors), distanceMetric)
        {
        }

        /// <summary>
        /// Creates a ball tree from a KD tree.
        /// Note: The underlying KD tree uses Euclidean distance for its splits, so metrics
        /// other than Euclidean may produce suboptimal tree structures. Ball pruning relies
        /// on the triangle inequality, so only metric-space distances are supported.
        /// </summary>
        /// <param name="kdTree"></param>
        /// <param name="distanceMetric"></param>
        /// <exception cref="NotSupportedException">Thrown when the distance metric does not satisfy the triangle inequality.</exception>
        public VectorBallTree(VectorKDTree<T> kdTree, DistanceMetric distanceMetric)
        {
            // Ball pruning (see KnnSearch) lower-bounds the distance to any vector in a ball
            // with d(query, centroid) - radius, which is only valid when the distance metric
            // satisfies the triangle inequality. Cosine, squared and inner-product distances
            // do not, so they are rejected here rather than silently returning wrong results.
            if (distanceMetric is not (DistanceMetric.Euclidean or DistanceMetric.Manhattan or DistanceMetric.Angular))
                throw new NotSupportedException($"{distanceMetric} is not a metric-space distance and is not supported by {nameof(VectorBallTree<T>)}. Use {DistanceMetric.Euclidean}, {DistanceMetric.Manhattan} or {DistanceMetric.Angular} instead.");

            DistanceMetric = distanceMetric;
            KDTree = kdTree;
            var vectors = kdTree.Vectors;
            _vectorDataSize = (int)vectors.VectorSize + 1;
            var vectorBuffer = new ArrayBufferWriter<T>();
            _kdTreeNodeIndexToVectorOffset = new((int)vectors.Size);

            // BFS to add corresponding ball nodes
            var queue = new Queue<uint>();
            queue.Enqueue(KDTree.RootNodeIndex);

            while (queue.Count > 0)
            {
                var nodeIndex = queue.Dequeue();
                var vectorIndices = KDTree.GetAllVectorIndices(nodeIndex).ToArray();

                // Find the centroid and distance from that centroid
                if (vectorIndices.Length > 1)
                {
                    // Find centroid
                    using var centroidBuilder = SpanAggregator<T>.GetOnlineAverage(vectors.VectorSize);
                    foreach (var index in vectorIndices)
                        centroidBuilder.Add(vectors[index]);
                    var centroid = centroidBuilder.Span;

                    // Calculate max distance to centroid
                    using var distances = vectors.FindDistancesFromVectorsToQuery(vectorIndices, centroid, distanceMetric);
                    var bestDistance = distances.Span.AsReadOnly().Maximum().Value;

                    // Guard against NaN radius
                    if (T.IsNaN(bestDistance))
                        bestDistance = T.Zero;

                    // Write the vector node
                    _kdTreeNodeIndexToVectorOffset[nodeIndex] = (uint)vectorBuffer.WrittenCount;
                    var vectorSpan = vectorBuffer.GetSpan(_vectorDataSize);
                    vectorSpan[0] = bestDistance;
                    centroid.CopyTo(vectorSpan[1..]);
                    vectorBuffer.Advance(_vectorDataSize);
                }

                // Add children nodes
                var node = KDTree.GetNodeByIndex(nodeIndex);
                if (node.HasLeftBranch)
                    queue.Enqueue(node.LeftNodeIndex!.Value);
                if (node.HasRightBranch)
                    queue.Enqueue(node.RightNodeIndex!.Value);
            }

            _vectorBuffer = vectorBuffer.WrittenMemory;
        }

        /// <summary>
        /// Distance metric
        /// </summary>
        public DistanceMetric DistanceMetric { get; }

        /// <summary>
        /// Vector store
        /// </summary>
        public IReadOnlyVectorStore<T> Vectors => KDTree.Vectors;

        /// <inheritdoc />
        public uint Size => Vectors.Size;

        /// <summary>
        /// The node index of the root node
        /// </summary>
        public uint RootNodeIndex => KDTree.RootNodeIndex;

        /// <summary>
        /// Underlying KD tree
        /// </summary>
        public VectorKDTree<T> KDTree { get; }

        /// <summary>
        /// Returns a node from a node index
        /// </summary>
        /// <param name="nodeIndex"></param>
        /// <returns></returns>
        public ReadOnlyNode GetNodeByIndex(uint nodeIndex)
        {
            return _kdTreeNodeIndexToVectorOffset.TryGetValue(nodeIndex, out var vectorOffset)
                ? new ReadOnlyNode(_vectorBuffer.Span.Slice((int)vectorOffset, _vectorDataSize), KDTree.GetNodeByIndex(nodeIndex))
                : new ReadOnlyNode([], KDTree.GetNodeByIndex(nodeIndex))
            ;
        }

        /// <summary>
        /// Searches for the best vector index relative to a query vector
        /// </summary>
        /// <param name="query">Query vector</param>
        /// <returns></returns>
        public (uint BestVectorIndex, T Distance) Search(ReadOnlySpan<T> query)
        {
            var temp = new FixedSizeSortedAscending1Array<uint, T>();
            KnnSearch(query, KDTree.RootNodeIndex, ref temp);
            temp.TryGetMinValue(out var bestVectorIndex);
            return (bestVectorIndex, temp.MinWeight);
        }

        /// <summary>
        /// Searches for N best results relative to a query vector
        /// </summary>
        /// <typeparam name="AT"></typeparam>
        /// <param name="query"></param>
        /// <returns></returns>
        public AT KnnSearch<AT>(ReadOnlySpan<T> query)
            where AT : IFixedSizeSortedArray<uint, T>, new()
        {
            var ret = new AT();
            KnnSearch(query, KDTree.RootNodeIndex, ref ret);
            return ret;
        }

        /// <summary>
        /// Iterative KNN search using a dynamic stack to handle trees of any depth.
        /// </summary>
        void KnnSearch<AT>(ReadOnlySpan<T> query, uint fromNodeIndex, ref AT results)
            where AT : IFixedSizeSortedArray<uint, T>
        {
            var stack = new Stack<uint>();
            stack.Push(fromNodeIndex);

            while (stack.Count > 0)
            {
                var nodeIndex = stack.Pop();
                var node = GetNodeByIndex(nodeIndex);

                // Check if leaf node
                bool hasLeft = node.HasLeftBranch;
                bool hasRight = node.HasRightBranch;

                if (!hasLeft && !hasRight)
                {
                    var leafDistance = Vectors[node.VectorIndex].FindDistance(query, DistanceMetric);
                    if (!T.IsNaN(leafDistance))
                        results.TryAdd(node.VectorIndex, leafDistance);
                    continue;
                }

                // Check ball radius against query distance from centroid. Pruning is only
                // valid once the result set is full - with a partial set, MaxWeight is not
                // the MaxSize-th nearest distance and pruning could discard vectors that
                // belong in the top MaxSize. The bound itself is only a lower bound on the
                // distances inside the ball because the constructor rejects metrics that do
                // not satisfy the triangle inequality.
                if (results.Size == results.MaxSize &&
                    node.Centroid.FindDistance(query, DistanceMetric) - node.Radius > results.MaxWeight)
                    continue;

                // The node's own vector is a member of this ball
                var distance = Vectors[node.VectorIndex].FindDistance(query, DistanceMetric);
                if (!T.IsNaN(distance))
                    results.TryAdd(node.VectorIndex, distance);

                // Push the farther ball first so that the closer ball is explored first,
                // which fills (and then prunes against) the result set as early as possible
                if (hasLeft && hasRight)
                {
                    var leftBound = GetLowerBound(node.LeftNodeIndex!.Value, query);
                    var rightBound = GetLowerBound(node.RightNodeIndex!.Value, query);
                    if (leftBound <= rightBound)
                    {
                        stack.Push(node.RightNodeIndex!.Value);
                        stack.Push(node.LeftNodeIndex!.Value);
                    }
                    else
                    {
                        stack.Push(node.LeftNodeIndex!.Value);
                        stack.Push(node.RightNodeIndex!.Value);
                    }
                }
                else if (hasLeft)
                    stack.Push(node.LeftNodeIndex!.Value);
                else
                    stack.Push(node.RightNodeIndex!.Value);
            }
        }

        /// <summary>
        /// Returns a lower bound on the distance from the query to any vector within the
        /// subtree rooted at the specified node. For balls this is d(query, centroid) -
        /// radius, which is valid because the distance metric satisfies the triangle
        /// inequality and every vector in the subtree lies within the radius of the
        /// centroid; for leaf nodes it is the exact distance to the single vector.
        /// </summary>
        T GetLowerBound(uint nodeIndex, ReadOnlySpan<T> query)
        {
            var node = GetNodeByIndex(nodeIndex);
            if (!node.HasLeftBranch && !node.HasRightBranch)
                return Vectors[node.VectorIndex].FindDistance(query, DistanceMetric);
            return node.Centroid.FindDistance(query, DistanceMetric) - node.Radius;
        }
    }
}
