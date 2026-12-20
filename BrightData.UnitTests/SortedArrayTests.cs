using System;
using System.Linq;
using System.Runtime.CompilerServices;
using AwesomeAssertions;
using Xunit;
using BrightData;
using BrightData.Types;
using BrightData.Types.Graph.Helper;

namespace BrightData.UnitTests
{
    public class SortedArrayTests
    {
        /// <summary>
        /// Mutable node used to verify in-place mutation through the reference returned by
        /// <see cref="IndexedSortedArray{T}.Find"/>
        /// </summary>
        struct MutableNode : IHaveSingleIndex
        {
            public uint Index { get; set; }
            public int Payload { get; set; }
        }

        [Fact]
        public void TestIndexedSortedArray()
        {
            var array = new IndexedSortedArray<GraphNodeIndex>(4);
            for (var i = 0U; i < 4; i++)
                array.Add(new(4-i));
            array.Size.Should().Be(4);
            array[0].Index.Should().Be(1);
            array[3].Index.Should().Be(4);
            array.TryFind(1, out var index).Should().BeTrue();
            index.Index.Should().Be(1);
        }

        [Fact]
        public void TestIndexedSortedArray_Empty()
        {
            var array = new IndexedSortedArray<GraphNodeIndex>();
            array.Size.Should().Be(0);
            array.Values.Length.Should().Be(0);
            array.Indices.Should().BeEmpty();

            ref var missing = ref array.Find(0);
            Unsafe.IsNullRef(ref missing).Should().BeTrue();

            array.TryFind(0, out var value).Should().BeFalse();
            value.Index.Should().Be(0);
        }

        [Fact]
        public void TestIndexedSortedArray_SingleItem()
        {
            var array = new IndexedSortedArray<GraphNodeIndex>();
            array.Add(new GraphNodeIndex(7));

            array.Size.Should().Be(1);
            array[0].Index.Should().Be(7);
            array[0U].Index.Should().Be(7);

            ref var found = ref array.Find(7);
            Unsafe.IsNullRef(ref found).Should().BeFalse();
            found.Index.Should().Be(7);

            ref var missing = ref array.Find(6);
            Unsafe.IsNullRef(ref missing).Should().BeTrue();

            array.TryFind(8, out _).Should().BeFalse();
        }

        [Fact]
        public void TestIndexedSortedArray_AscendingInsertion()
        {
            // ascending adds always land at the end, exercising the no-shuffle insert path
            var array = new IndexedSortedArray<GraphNodeIndex>();
            for (var i = 1U; i <= 10; i++)
                array.Add(new GraphNodeIndex(i));

            array.Size.Should().Be(10);
            for (var i = 0U; i < 10; i++)
                array[i].Index.Should().Be(i + 1);
            array.TryFind(10, out var value).Should().BeTrue();
            value.Index.Should().Be(10);
        }

        [Fact]
        public void TestIndexedSortedArray_MixedInsertionOrder()
        {
            var array = new IndexedSortedArray<GraphNodeIndex>(4);
            foreach (var index in new uint[] { 3, 1, 4, 5, 9, 2, 6 })
                array.Add(new GraphNodeIndex(index));

            var sorted = array.Values.ToArray().Select(x => x.Index).ToArray();
            sorted.Should().Equal(new uint[] { 1, 2, 3, 4, 5, 6, 9 });
            array.Indices.ToArray().Should().Equal(new uint[] { 1, 2, 3, 4, 5, 6, 9 });
            array.Size.Should().Be(7);

            // every stored index is findable; gaps and out-of-range probes are not
            foreach (var index in sorted)
            {
                array.TryFind(index, out var value).Should().BeTrue();
                value.Index.Should().Be(index);
                ref var found = ref array.Find(index);
                Unsafe.IsNullRef(ref found).Should().BeFalse();
                found.Index.Should().Be(index);
            }
            array.TryFind(0, out _).Should().BeFalse();   // below the minimum
            array.TryFind(7, out _).Should().BeFalse();   // gap
            array.TryFind(99, out _).Should().BeFalse();  // above the maximum
            ref var gap = ref array.Find(7);
            Unsafe.IsNullRef(ref gap).Should().BeTrue();
        }

        [Fact]
        public void TestIndexedSortedArray_DuplicateIndices()
        {
            var array = new IndexedSortedArray<GraphNodeIndex>();
            array.Add(new GraphNodeIndex(5));
            array.Add(new GraphNodeIndex(3));
            array.Add(new GraphNodeIndex(5));

            // documented behavior: the duplicate is kept and inserted after the existing item
            array.Size.Should().Be(3);
            array.Values.ToArray().Select(x => x.Index).ToArray().Should().Equal(new uint[] { 3, 5, 5 });

            array.TryFind(5, out var value).Should().BeTrue();
            value.Index.Should().Be(5);
            ref var found = ref array.Find(5);
            Unsafe.IsNullRef(ref found).Should().BeFalse();
            found.Index.Should().Be(5);
        }

        [Fact]
        public void TestIndexedSortedArray_GrowsBeyondCapacity()
        {
            var array = new IndexedSortedArray<GraphNodeIndex>(2);
            for (var i = 0U; i < 100; i++)
                array.Add(new GraphNodeIndex(i));

            array.Size.Should().Be(100);
            for (var i = 0U; i < 100; i++)
            {
                array[i].Index.Should().Be(i);
                array.TryFind(i, out var value).Should().BeTrue();
                value.Index.Should().Be(i);
            }
        }

        [Fact]
        public void TestIndexedSortedArray_FindRefSupportsMutation()
        {
            var array = new IndexedSortedArray<MutableNode>();
            array.Add(new MutableNode { Index = 1, Payload = 10 });
            array.Add(new MutableNode { Index = 2, Payload = 20 });

            ref var node = ref array.Find(2);
            Unsafe.IsNullRef(ref node).Should().BeFalse();
            node.Payload = 42;

            // the mutation is visible through the array without re-lookup
            array[1].Payload.Should().Be(42);
            ref var found = ref array.Find(2);
            found.Payload.Should().Be(42);
        }

        [Fact]
        public void TestIndexedSortedArray_Indexers()
        {
            var array = new IndexedSortedArray<GraphNodeIndex>(2);
            array.Add(new GraphNodeIndex(10));
            array.Add(new GraphNodeIndex(20));

            array[0].Index.Should().Be(10);
            array[1].Index.Should().Be(20);
            array[0U].Index.Should().Be(10);
            array[1U].Index.Should().Be(20);

            ((Action)(() => _ = array[2])).Should().Throw<ArgumentOutOfRangeException>();
            ((Action)(() => _ = array[-1])).Should().Throw<ArgumentOutOfRangeException>();
            ((Action)(() => _ = array[2U])).Should().Throw<ArgumentOutOfRangeException>();
            // a uint beyond int range must not wrap around to a negative index
            ((Action)(() => _ = array[uint.MaxValue])).Should().Throw<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void TestIndexedSortedArray_ImplementsIHaveIndices()
        {
            var array = new IndexedSortedArray<GraphNodeIndex>();
            array.Add(new GraphNodeIndex(2));
            array.Add(new GraphNodeIndex(1));

            IHaveIndices indices = array;
            indices.Indices.ToArray().Should().Equal(new uint[] { 1, 2 });
            array.Values.ToArray().Select(x => x.Index).ToArray().Should().Equal(new uint[] { 1, 2 });
        }
    }
}