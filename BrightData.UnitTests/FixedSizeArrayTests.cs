using BrightData.Types;
using AwesomeAssertions;
using Xunit;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BrightData.UnitTests
{
    public class FixedSizeArrayTests
    {
        static IFixedSizeSortedArray<uint, float> Create(bool descending, int size) => (descending, size) switch
        {
            (false, 1) => new FixedSizeSortedAscending1Array<uint, float>(),
            (false, 2) => new FixedSizeSortedAscending2Array<uint, float>(),
            (false, 3) => new FixedSizeSortedAscending3Array<uint, float>(),
            (true, 1) => new FixedSizeSortedDescending1Array<uint, float>(),
            (true, 2) => new FixedSizeSortedDescending2Array<uint, float>(),
            (true, 3) => new FixedSizeSortedDescending3Array<uint, float>(),
            _ => throw new ArgumentOutOfRangeException(nameof(size)),
        };

        static List<(uint Value, float Weight)> SortModel(List<(uint Value, float Weight)> model, bool descending)
        {
            var sorted = model.ToList();
            sorted.Sort((x, y) => descending ? y.Weight.CompareTo(x.Weight) : x.Weight.CompareTo(y.Weight));
            return sorted;
        }

        /// <summary>
        /// Verifies the complete array state (size, sorted spans, indexer, elements, weights and
        /// min/max value accessors) against an independently maintained model of the contents.
        /// </summary>
        static void AssertState(IFixedSizeSortedArray<uint, float> array, bool descending, List<(uint Value, float Weight)> model)
        {
            var expected = SortModel(model, descending);
            array.Size.Should().Be((byte)expected.Count);

            for (var i = 0; i < expected.Count; i++) {
                array.Values[i].Should().Be(expected[i].Value, $"Values[{i}]");
                array.Weights[i].Should().Be(expected[i].Weight, $"Weights[{i}]");
                var (value, weight) = array[(uint)i];
                value.Should().Be(expected[i].Value, $"indexer[{i}].Value");
                weight.Should().Be(expected[i].Weight, $"indexer[{i}].Weight");
            }

            array.Elements.ToArray().Should().ContainInOrder(expected.ToArray());

            if (expected.Count == 0) {
                array.MinWeight.Should().Be(float.MaxValue);
                array.MaxWeight.Should().Be(float.MinValue);
                array.TryGetMinValue(out var emptyMin).Should().BeFalse();
                emptyMin.Should().Be(0);
                array.TryGetMaxValue(out var emptyMax).Should().BeFalse();
                emptyMax.Should().Be(0);
            }
            else {
                // for ascending arrays the smallest weight sorts first; for descending it sorts last
                var (minEntry, maxEntry) = descending ? (expected[^1], expected[0]) : (expected[0], expected[^1]);
                array.MinWeight.Should().Be(minEntry.Weight);
                array.MaxWeight.Should().Be(maxEntry.Weight);
                array.TryGetMinValue(out var minValue).Should().BeTrue();
                minValue.Should().Be(minEntry.Value);
                array.TryGetMaxValue(out var maxValue).Should().BeTrue();
                maxValue.Should().Be(maxEntry.Value);
            }
        }
        [Theory]
        [InlineData(false, 1)]
        [InlineData(false, 2)]
        [InlineData(false, 3)]
        [InlineData(true, 1)]
        [InlineData(true, 2)]
        [InlineData(true, 3)]
        public void TestSortedArrayContract(bool descending, int size)
        {
            var array = Create(descending, size);
            var model = new List<(uint Value, float Weight)>();

            array.MaxSize.Should().Be((byte)size);

            // empty state
            AssertState(array, descending, model);

            // fill with distinct weights in an order that exercises shifting and appending
            float[] weights = { 0.7f, 0.2f, 0.5f };
            for (var i = 0; i < size; i++) {
                array.TryAdd((uint)(11 + i), weights[i]).Should().BeTrue();
                model.Add(((uint)(11 + i), weights[i]));
            }
            AssertState(array, descending, model);

            // the array is now full: duplicates of existing (value, weight) pairs are
            // rejected when uniqueness is enforced
            foreach (var entry in model) {
                array.TryAdd(entry.Value, entry.Weight).Should().BeFalse();
            }
            AssertState(array, descending, model);

            // a different value at the worst stored weight is rejected when full, as is any worse weight
            float worst = descending ? model.Min(e => e.Weight) : model.Max(e => e.Weight);
            array.TryAdd(77, worst).Should().BeFalse();
            float worse = descending ? worst - 0.3f : worst + 0.3f;
            array.TryAdd(88, worse).Should().BeFalse();
            // re-adding the worst element's own pair is rejected even when uniqueness is
            // not enforced, because the full check only admits strictly better weights
            var worstEntry = model.First(e => e.Weight == worst);
            array.TryAdd(worstEntry.Value, worst, false).Should().BeFalse();
            AssertState(array, descending, model);

            // a strictly better weight replaces the worst element when full
            float better = descending ? worst + 0.05f : worst - 0.05f;
            array.TryAdd(99, better).Should().BeTrue();
            model.Remove(worstEntry);
            model.Add((99, better));
            AssertState(array, descending, model);

            // out of range removal throws
            ((Action)(() => array.RemoveAt((byte)array.Size))).Should().Throw<ArgumentOutOfRangeException>();

            // removing a middle element (when there is one) shifts the remaining elements
            if (size > 1) {
                var sorted = SortModel(model, descending);
                array.RemoveAt(1).Should().Be(sorted[1].Value);
                model.Remove(sorted[1]);
                AssertState(array, descending, model);
            }

            // drain the array, verifying state after every removal
            while (model.Count > 0) {
                var sorted = SortModel(model, descending);
                array.RemoveAt(0).Should().Be(sorted[0].Value);
                model.Remove(sorted[0]);
                AssertState(array, descending, model);
            }

            // removal from an empty array throws and the indexer rejects any index
            ((Action)(() => array.RemoveAt(0))).Should().Throw<ArgumentOutOfRangeException>();
            ((Action)(() => { var _ = array[(uint)size]; })).Should().Throw<ArgumentOutOfRangeException>();
        }
        [Theory]
        [InlineData(false, 1)]
        [InlineData(false, 2)]
        [InlineData(false, 3)]
        [InlineData(true, 1)]
        [InlineData(true, 2)]
        [InlineData(true, 3)]
        public void TestEqualityAcrossSizes(bool descending, int size)
        {
            var a = Create(descending, size);
            var b = Create(descending, size);

            // two empty arrays are equal
            a.Equals(b).Should().BeTrue();
            a.GetHashCode().Should().Be(b.GetHashCode());

            // the same content added in a different order is equal
            if (size == 1) {
                a.TryAdd(1, 0.5f).Should().BeTrue();
                b.TryAdd(1, 0.5f).Should().BeTrue();
            }
            else {
                a.TryAdd(1, 0.5f).Should().BeTrue();
                a.TryAdd(2, 0.3f).Should().BeTrue();
                b.TryAdd(2, 0.3f).Should().BeTrue();
                b.TryAdd(1, 0.5f).Should().BeTrue();
            }
            a.Equals(b).Should().BeTrue();
            b.Equals(a).Should().BeTrue();
            a.GetHashCode().Should().Be(b.GetHashCode());

            // different content is not equal
            var c = Create(descending, size);
            c.TryAdd(3, 0.9f);
            a.Equals(c).Should().BeFalse();
            c.Equals(a).Should().BeFalse();

            // null is never equal to an array (kept last: Equals(null) marks the variable
            // possibly-null in the compiler's flow analysis, causing false CS8602 warnings)
            a.Equals(null).Should().BeFalse();
        }

        [Theory]
        [InlineData(false, 1)]
        [InlineData(false, 2)]
        [InlineData(false, 3)]
        [InlineData(true, 1)]
        [InlineData(true, 2)]
        [InlineData(true, 3)]
        public void TestContainsAndClearAcrossSizes(bool descending, int size)
        {
            // Contains and Clear are members of the concrete structs rather than the interface,
            // so dispatch dynamically here
            dynamic array = Create(descending, size);

            bool added = array.TryAdd(10u, 0.5f, true);
            added.Should().BeTrue();
            if (size > 1) {
                added = array.TryAdd(20u, 0.3f, true);
                added.Should().BeTrue();
            }
            bool contains = array.Contains(10u);
            contains.Should().BeTrue();
            if (size > 1) {
                contains = array.Contains(20u);
                contains.Should().BeTrue();
            }
            contains = array.Contains(30u);
            contains.Should().BeFalse();

            array.Clear();
            byte clearedSize = array.Size;
            clearedSize.Should().Be((byte)0);
            contains = array.Contains(10u);
            contains.Should().BeFalse();
            uint emptyValue;
            bool emptyMin = array.TryGetMinValue(out emptyValue);
            emptyMin.Should().BeFalse();

            // the array is reusable after Clear
            added = array.TryAdd(30u, 0.9f, true);
            added.Should().BeTrue();
            clearedSize = array.Size;
            clearedSize.Should().Be((byte)1);
            contains = array.Contains(30u);
            contains.Should().BeTrue();
        }
        [Fact]
        public void TestAscending()
        {
            var array = new FixedSizeSortedAscending2Array<uint, float>();
            array.TryAdd(1, 0.5f).Should().BeTrue();
            array.TryAdd(1, 0.5f).Should().BeFalse();
            array.TryAdd(2, 0.3f).Should().BeTrue();
            array.TryAdd(3, 0.8f).Should().BeFalse();
            array.TryGetMinValue(out var min).Should().BeTrue();
            min.Should().Be(2);
            array.TryGetMaxValue(out var max).Should().BeTrue();
            max.Should().Be(1);
            array.RemoveAt(0);
            array.Size.Should().Be(1);
            array.TryGetMinValue(out min).Should().BeTrue();
            min.Should().Be(1);
        }

        [Fact]
        public void TestDescending()
        {
            var array = new FixedSizeSortedDescending2Array<uint, float>();
            array.TryAdd(1, 0.5f).Should().BeTrue();
            array.TryAdd(1, 0.5f).Should().BeFalse();
            array.TryAdd(2, 0.8f).Should().BeTrue();
            array.TryAdd(3, 0.3f).Should().BeFalse();
            array.TryGetMinValue(out var min).Should().BeTrue();
            min.Should().Be(1);
            array.TryGetMaxValue(out var max).Should().BeTrue();
            max.Should().Be(2);
            array.RemoveAt(0);
            array.Size.Should().Be(1);
            array.TryGetMaxValue(out max).Should().BeTrue();
            max.Should().Be(1);
        }

        [Fact]
        public void TestSingle()
        {
            var array = new FixedSizeSortedAscending1Array<uint, float>();
            array.TryAdd(1, 0.2f).Should().BeTrue();
            array.TryAdd(2, 0.3f).Should().BeFalse();
            array.TryAdd(3, 0.1f).Should().BeTrue();
            array.TryGetMinValue(out var min).Should().BeTrue();
            array.TryGetMaxValue(out var max).Should().BeTrue();
            max.Should().Be(min);
            array.MaxWeight.Should().Be(array.MinWeight);
            array.RemoveAt(0);
            array.Size.Should().Be(0);
            array.TryGetMinValue(out var emptyMin).Should().BeFalse();
            emptyMin.Should().Be(0);
            array.TryGetMaxValue(out var emptyMax).Should().BeFalse();
            emptyMax.Should().Be(0);
        }

        [Fact]
        public void TestEqualityAndHashCode()
        {
            var a = new FixedSizeSortedAscending4Array<uint, float>();
            var b = new FixedSizeSortedAscending4Array<uint, float>();
            a.TryAdd(1, 0.5f).Should().BeTrue();
            a.TryAdd(2, 0.3f).Should().BeTrue();
            b.TryAdd(2, 0.3f).Should().BeTrue();
            b.TryAdd(1, 0.5f).Should().BeTrue();
            a.Equals(b).Should().BeTrue();
            (a == b).Should().BeTrue();
            a.GetHashCode().Should().Be(b.GetHashCode());

            b.TryAdd(3, 0.1f).Should().BeTrue();
            a.Equals(b).Should().BeFalse();
            (a == b).Should().BeFalse();
            a.GetHashCode().Should().NotBe(b.GetHashCode());
        }

        [Fact]
        public void TestClear()
        {
            var array = new FixedSizeSortedAscending2Array<uint, float>();
            array.TryAdd(1, 0.5f).Should().BeTrue();
            array.TryAdd(2, 0.3f).Should().BeTrue();
            array.Clear();
            array.Size.Should().Be(0);
            array.TryGetMinValue(out _).Should().BeFalse();
        }
    }
}
