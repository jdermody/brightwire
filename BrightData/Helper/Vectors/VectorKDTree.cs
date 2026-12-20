using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using BrightData.Types;

namespace BrightData.Helper.Vectors
{
    /// <summary>
    /// KD Tree for vectors
    /// 
    /// Note: Splits are axis-aligned and search distances are Euclidean. When a different
    /// distance metric is required, use VectorBallTree with a metric-space distance
    /// (Euclidean, Manhattan or Angular) instead.
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public class VectorKDTree<T> : IHaveSize, ISupportKnnSearch<T>
        where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        readonly ref struct TempNode(uint nodeIndex, Span<uint> indices)
        {
            readonly Span<uint> _indices = indices;

            public uint NodeIndex => nodeIndex;

            public uint? LeftNodeIndex
            {
                set => _indices[1] = value ?? uint.MaxValue;
            }
            public uint? RightNodeIndex
            {
                set => _indices[2] = value ?? uint.MaxValue;
            }
        }

        /// <summary>
        /// Node in the tree
        /// </summary>
        /// <param name="indices">Span that contains the node data</param>
        public readonly ref struct ReadOnlyNode(ReadOnlySpan<uint> indices)
        {
            readonly ReadOnlySpan<uint> _indices = indices;

            /// <summary>
            /// Vector index
            /// </summary>
            public uint VectorIndex => _indices[0];

            /// <summary>
            /// Left node index
            /// </summary>
            public uint? LeftNodeIndex => _indices[1] == uint.MaxValue ? null : _indices[1];

            /// <summary>
            /// Right node index
            /// </summary>
            public uint? RightNodeIndex => _indices[2] == uint.MaxValue ? null : _indices[2];

            /// <summary>
            /// True if the node has a left branch
            /// </summary>
            public bool HasLeftBranch => _indices[1] != uint.MaxValue;

            /// <summary>
            /// True if the node has a right branch
            /// </summary>
            public bool HasRightBranch => _indices[2] != uint.MaxValue;

            /// <summary>
            /// Deconstructs the node
            /// </summary>
            /// <param name="vectorIndex"></param>
            /// <param name="left"></param>
            /// <param name="right"></param>
            public void Deconstruct(out uint vectorIndex, out uint? left, out uint? right)
            {
                vectorIndex = VectorIndex;
                left = LeftNodeIndex;
                right = RightNodeIndex;
            }
        }

        readonly ArrayBufferWriter<uint> _indexBuffer;

        /// <summary>
        /// Creates a vector kd tree from all vectors in the vector store
        /// </summary>
        /// <param name="vectors"></param>
        public VectorKDTree(IReadOnlyVectorStore<T> vectors)
        {
            if (vectors.Size == 0)
                throw new ArgumentException("Vector store must contain at least one vector", nameof(vectors));

            Vectors = vectors;
            _indexBuffer = new((int)vectors.Size * 3);
            TreeDepth = 0;
            BuildTree(vectors.Size.AsRange().ToArray(), 0);
        }

        /// <inheritdoc />
        public uint Size => Vectors.Size;

        /// <summary>
        /// Vector store
        /// </summary>
        public IReadOnlyVectorStore<T> Vectors { get; }

        /// <summary>
        /// The node index of the root node
        /// </summary>
        public uint RootNodeIndex => 0U;

        /// <summary>
        /// The depth of the tree (0 for a single node, increasing with tree height)
        /// </summary>
        public int TreeDepth { get; private set; }

        // NOTE: The index buffer is pre-sized in the constructor to hold exactly Size * 3
        // uints and exactly Size nodes are created (one per vector), so the buffer never
        // grows after construction. That is what keeps the spans held by TempNode valid
        // across the recursive BuildTree calls - do not change the node width (3 uints)
        // or the pre-sizing without revisiting this assumption.
        TempNode CreateNode(uint vectorIndex)
        {
            var nodeIndex = (uint)_indexBuffer.WrittenCount;
            var ret = _indexBuffer.GetSpan(3);
            ret[0] = vectorIndex;
            ret[1] = uint.MaxValue;
            ret[2] = uint.MaxValue;
            _indexBuffer.Advance(3);
            return new TempNode(nodeIndex, ret);
        }

        /// <summary>
        /// Builds the tree. Returns the node index of the root of the subtree.
        /// </summary>
        uint? BuildTree(uint[] vectorIndices, int depth)
        {
            if (vectorIndices.Length == 0)
                return null;

            if (vectorIndices.Length == 1)
            {
                var leafNode = CreateNode(vectorIndices[0]);
                TreeDepth = System.Math.Max(TreeDepth, depth);
                return leafNode.NodeIndex;
            }

            var axis = depth % (int)Vectors.VectorSize;

            // Use quickselect to partition around the median (O(n) instead of O(n log n))
            QuickSelectMedian(vectorIndices, 0, vectorIndices.Length, axis);
            var medianIndex = vectorIndices.Length / 2;
            var vectorIndex = vectorIndices[medianIndex];

            var currentNode = CreateNode(vectorIndex);

            // Build left subtree from elements before median
            var leftCount = medianIndex;
            uint? leftNodeIndex;
            if (leftCount > 0)
            {
                var leftIndices = new uint[leftCount];
                Array.Copy(vectorIndices, 0, leftIndices, 0, leftCount);
                leftNodeIndex = BuildTree(leftIndices, depth + 1);
            }
            else
            {
                leftNodeIndex = null;
            }

            // Build right subtree from elements after median
            var rightStart = medianIndex + 1;
            var rightCount = vectorIndices.Length - rightStart;
            uint? rightNodeIndex;
            if (rightCount > 0)
            {
                var rightIndices = new uint[rightCount];
                Array.Copy(vectorIndices, rightStart, rightIndices, 0, rightCount);
                rightNodeIndex = BuildTree(rightIndices, depth + 1);
            }
            else
            {
                rightNodeIndex = null;
            }

            currentNode.LeftNodeIndex = leftNodeIndex;
            currentNode.RightNodeIndex = rightNodeIndex;

            TreeDepth = System.Math.Max(TreeDepth, depth);
            return currentNode.NodeIndex;
        }

        /// <summary>
        /// Partitions the span in-place using iterative quickselect (Bentley-McIlroy
        /// three-way partitioning) so that the element that belongs at the median
        /// position ends up there, with smaller elements before and larger elements
        /// after (sorted by axis value). The three-way partition keeps this O(n) even
        /// when the data contains many duplicate values.
        /// </summary>
        void QuickSelectMedian(Span<uint> indices, int lo, int hi, int axis)
        {
            // hi is exclusive; the element at this rank must end up as the median
            var target = lo + (hi - lo) / 2;
            while (lo < hi)
            {
                // Choose pivot value using median-of-three to avoid O(n^2) on sorted input
                var mid = lo + (hi - lo) / 2;
                var pivot = Vectors[MedianOfThree(indices, lo, mid, hi - 1, axis)][axis];

                // Three-way (Dutch national flag) partition of [lo, hi) around the pivot:
                // [lo, lt) < pivot, [lt, gt] == pivot, (gt, hi) > pivot
                var lt = lo;
                var i = lo;
                var gt = hi - 1;
                while (i <= gt)
                {
                    var comparison = Vectors[indices[i]][axis].CompareTo(pivot);
                    if (comparison < 0)
                    {
                        (indices[i], indices[lt]) = (indices[lt], indices[i]);
                        lt++;
                        i++;
                    }
                    else if (comparison > 0)
                    {
                        (indices[i], indices[gt]) = (indices[gt], indices[i]);
                        gt--;
                    }
                    else
                    {
                        i++;
                    }
                }

                // Narrow toward the target rank, or stop when it falls within the block
                // of elements equal to the pivot (any of them is a valid median)
                if (target < lt)
                    hi = lt;
                else if (target > gt)
                    lo = gt + 1;
                else
                    return;
            }
        }

        /// <summary>
        /// Returns the vector index of the median-of-three pivot (by axis comparison).
        /// </summary>
        uint MedianOfThree(Span<uint> indices, int a, int b, int c, int axis)
        {
            var va = Vectors[indices[a]][axis];
            var vb = Vectors[indices[b]][axis];
            var vc = Vectors[indices[c]][axis];

            // Simple comparison chain to find the middle value
            if (va.CompareTo(vb) <= 0)
            {
                // va <= vb
                if (vb.CompareTo(vc) <= 0)
                    return indices[b]; // va <= vb <= vc
                if (va.CompareTo(vc) <= 0)
                    return indices[c]; // va <= vc < vb
                return indices[a];     // vc < va <= vb
            }
            else
            {
                // vb < va
                if (va.CompareTo(vc) <= 0)
                    return indices[a]; // vb < va <= vc
                if (vb.CompareTo(vc) <= 0)
                    return indices[c]; // vb <= vc < va
                return indices[b];     // vc < vb < va
            }
        }

        /// <summary>
        /// Returns a node by index
        /// </summary>
        /// <param name="nodeIndex"></param>
        /// <returns></returns>
        public ReadOnlyNode GetNodeByIndex(uint nodeIndex) => new(_indexBuffer.WrittenSpan.Slice((int)nodeIndex, 3));

        /// <summary>
        /// Finds a node by vector index
        /// </summary>
        /// <param name="vectorIndex"></param>
        /// <returns></returns>
        /// <exception cref="ArgumentException"></exception>
        public ReadOnlyNode GetNodeByVectorIndex(uint vectorIndex)
        {
            var stack = new Stack<uint>();
            stack.Push(RootNodeIndex);

            while (stack.Count > 0)
            {
                var node = GetNodeByIndex(stack.Pop());
                if (node.VectorIndex == vectorIndex)
                    return node;
                var left = node.LeftNodeIndex;
                var right = node.RightNodeIndex;
                if (left.HasValue)
                    stack.Push(left.Value);
                if (right.HasValue)
                    stack.Push(right.Value);
            }

            throw new ArgumentException($"Node with vector index {vectorIndex} was not found");
        }

        /// <summary>
        /// Finds the closest node relative to the query vector
        /// </summary>
        /// <param name="query">Query vector</param>
        /// <returns></returns>
        public (uint BestVectorIndex, T Distance) Search(ReadOnlySpan<T> query)
        {
            var temp = new FixedSizeSortedAscending1Array<uint, T>();
            KnnSearchIterative(query, RootNodeIndex, 0, ref temp);
            temp.TryGetMinValue(out var bestVectorIndex);
            return (bestVectorIndex, temp.MinWeight);
        }

        /// <summary>
        /// Finds the closest N nodes relative to the query vector
        /// </summary>
        /// <typeparam name="AT"></typeparam>
        /// <param name="query"></param>
        /// <returns></returns>
        public AT KnnSearch<AT>(ReadOnlySpan<T> query)
            where AT : IFixedSizeSortedArray<uint, T>, new()
        {
            var ret = new AT();
            KnnSearchIterative(query, RootNodeIndex, 0, ref ret);
            return ret;
        }

        /// <summary>
        /// Iterative KNN search using an explicit stack to avoid stack overflow.
        /// </summary>
        void KnnSearchIterative<AT>(ReadOnlySpan<T> query, uint rootNodeIndex, int rootDepth, ref AT results)
            where AT : IFixedSizeSortedArray<uint, T>
        {
            var stack = new Stack<(uint NodeIndex, int Depth)>();
            stack.Push((rootNodeIndex, rootDepth));

            while (stack.Count > 0)
            {
                var (nodeIndex, depth) = stack.Pop();
                var node = GetNodeByIndex(nodeIndex);
                var nodeVector = Vectors[node.VectorIndex];

                // Compare to node vector
                var distance = query.EuclideanDistance(nodeVector);
                results.TryAdd(node.VectorIndex, distance);

                bool hasLeft = node.HasLeftBranch;
                bool hasRight = node.HasRightBranch;

                // Two branches
                if (hasLeft && hasRight)
                {
                    var axis = depth % (int)Vectors.VectorSize;
                    var qv = query[axis];
                    var nv = nodeVector[axis];
                    var diff = T.Abs(qv - nv);

                    var (closestBranch, farthestBranch) = qv.CompareTo(nv) >= 0
                        ? (node.RightNodeIndex!.Value, node.LeftNodeIndex!.Value)
                        : (node.LeftNodeIndex!.Value, node.RightNodeIndex!.Value);

                    // Push farthest branch first (processed last)
                    // Only search farthest branch if it could contain closer results
                    if (diff <= results.MaxWeight)
                        stack.Push((farthestBranch, depth + 1));

                    // Push closest branch (processed first)
                    stack.Push((closestBranch, depth + 1));
                }
                // Single branch
                else if (hasLeft)
                {
                    stack.Push((node.LeftNodeIndex!.Value, depth + 1));
                }
                else if (hasRight)
                {
                    stack.Push((node.RightNodeIndex!.Value, depth + 1));
                }
                // Leaf node: nothing to push
            }
        }

        /// <summary>
        /// Returns all vector indices at or as children of the specified node index
        /// </summary>
        /// <param name="nodeIndex">Node index to query</param>
        /// <returns></returns>
        public IEnumerable<uint> GetAllVectorIndices(uint nodeIndex)
        {
            var stack = new Stack<uint>();
            stack.Push(nodeIndex);

            while (stack.Count > 0)
            {
                var (vectorIndex, left, right) = GetNodeByIndex(stack.Pop());
                yield return vectorIndex;
                if (left.HasValue)
                    stack.Push(left.Value);
                if (right.HasValue)
                    stack.Push(right.Value);
            }
        }
    }
}
