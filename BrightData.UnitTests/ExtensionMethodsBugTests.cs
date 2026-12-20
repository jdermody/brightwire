using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    /// <summary>
    /// Regression tests for the ExtensionMethods defects identified during review. The defects are
    /// now fixed; each former defect test asserts the correct (desired) behaviour of the fixed
    /// implementation and guards against reintroduction of the bug. The comment above each test
    /// identifies the original defect it covers. Control tests assert adjacent behaviour that must
    /// not change as a side effect of the fixes.
    /// </summary>
    public class ExtensionMethodsBugTests : UnitTestBase
    {
        #region MultiBinarySearchIndices (ExtensionMethods.Span.cs)

        // DEFECT (off-by-one): 'last' is seeded to index + 1, but the expansion loop only validates
        // span[last + 1], so the element immediately after the match is always included in the
        // result even when it does not match.
        [Fact]
        public void MultiBinarySearchIndices_SingleMatchInMiddle_ReturnsOnlyMatchingIndex()
        {
            ReadOnlySpan<float> span = [1, 2, 3];

            var indices = span.MultiBinarySearchIndices(2f);

            indices.Should().Equal(new uint[] { 1u });
        }

        // DEFECT (off-by-one at the start boundary): same defect - a match at index 0 still pulls
        // index 1 into the result even though span[1] does not match.
        [Fact]
        public void MultiBinarySearchIndices_SingleMatchAtStart_ReturnsOnlyMatchingIndex()
        {
            ReadOnlySpan<float> span = [2, 3];

            var indices = span.MultiBinarySearchIndices(2f);

            indices.Should().Equal(new uint[] { 0u });
        }

        // DEFECT (out-of-range index): when the match is the final element of the span, 'last' is
        // seeded to span.Length and the inclusive result loop emits an index that no longer
        // addresses the span - callers using the result to index the span would go out of bounds.
        [Fact]
        public void MultiBinarySearchIndices_SingleMatchAtEnd_ReturnsOnlyMatchingIndex()
        {
            ReadOnlySpan<float> span = [1, 2, 3, 4, 5];

            var indices = span.MultiBinarySearchIndices(5f);

            // Buggy result is [4, 5]: index 5 does not address the span (valid indices are 0..4)
            indices.Should().Equal(new uint[] { 4u });
        }

        // DEFECT (inconsistency between siblings): MultiBinarySearchSpan returns the correct run
        // for the same input while MultiBinarySearchIndices returns a different, wrong set of
        // indices - the two methods must agree.
        [Fact]
        public void MultiBinarySearchIndices_ShouldAgreeWithMultiBinarySearchSpan()
        {
            ReadOnlySpan<float> span = [1, 2, 3];

            var indices = span.MultiBinarySearchIndices(2f);
            var values = span.MultiBinarySearchSpan(2f);

            indices.Length.Should().Be(values.Length, "the indices must address exactly the values MultiBinarySearchSpan returns");
        }

        // CONTROL: a value that is not present returns an empty result (already correct).
        [Fact]
        public void MultiBinarySearchIndices_NoMatch_ReturnsEmpty()
        {
            ReadOnlySpan<float> span = [1, 2, 3];

            var indices = span.MultiBinarySearchIndices(9f);

            indices.Should().BeEmpty();
        }

        // CONTROL: the sibling MultiBinarySearchSpan is implemented correctly for the same input
        // that breaks MultiBinarySearchIndices, confirming the defect is isolated to the indices variant.
        [Fact]
        public void MultiBinarySearchSpan_SingleMatch_ReturnsOnlyMatchingValue()
        {
            ReadOnlySpan<float> span = [1, 2, 3];

            var values = span.MultiBinarySearchSpan(2f);

            values.ToArray().Should().Equal(new float[] { 2f });
        }

        #endregion

        #region AsRange(int, int) (ExtensionMethods.cs)

        // DEFECT (integer overflow in the guard): 'int.MaxValue - start + 1' wraps to int.MinValue
        // when start == 0, so the guard 'count > int.MinValue' rejects every valid count and the
        // method throws for any call with start = 0.
        [Fact]
        public void AsRange_IntOverload_WithZeroStart_ShouldNotThrow()
        {
            Func<uint[]> act = () => 5.AsRange(0).ToArray();

            act.Should().NotThrow("start = 0 is a valid origin for a range");
            act().Should().Equal(new uint[] { 0, 1, 2, 3, 4 });
        }

        // DEFECT (integer overflow in the guard): same overflow - an empty range starting at 0 is
        // valid but is rejected as well.
        [Fact]
        public void AsRange_IntOverload_EmptyRangeWithZeroStart_ShouldNotThrow()
        {
            Func<uint[]> act = () => 0.AsRange(0).ToArray();

            act.Should().NotThrow("an empty range from 0 is valid");
            act().Should().BeEmpty();
        }

        // CONTROL: a non-zero start does not overflow the guard and already works.
        [Fact]
        public void AsRange_IntOverload_WithNonZeroStart_Works()
        {
            5.AsRange(1).ToArray().Should().Equal(new uint[] { 1, 2, 3, 4, 5 });
        }

        // CONTROL: the uint overload computes the guard in uint arithmetic, which cannot overflow,
        // and already handles start = 0 - highlighting the asymmetry with the int overload.
        [Fact]
        public void AsRange_UintOverload_WithZeroStart_Works()
        {
            5u.AsRange(0u).ToArray().Should().Equal(new uint[] { 0, 1, 2, 3, 4 });
        }

        // CONTROL: a range that genuinely does not fit within int.MaxValue must keep throwing, so a
        // fix for the start = 0 overflow must not relax this validation.
        [Fact]
        public void AsRange_IntOverload_GenuineOverflow_StillThrows()
        {
            Func<uint[]> act = () => 3.AsRange(int.MaxValue - 1).ToArray();

            act.Should().Throw<ArgumentOutOfRangeException>();
        }

        #endregion

        #region AsRange(uint, uint) (ExtensionMethods.cs)
    
        // DEFECT (off-by-one boundary in the guard): 'count > (uint)int.MaxValue - start + 1' allowed
        // start = 0, count = int.MaxValue + 1 through, after which (int)count wrapped negative and
        // Enumerable.Range threw ArgumentOutOfRangeException from deep inside rather than the guard.
        // The guard now uses ulong arithmetic and must reject this boundary case directly.
        [Fact]
        public void AsRange_UintOverload_CountBeyondIntMaxValue_ThrowsFromGuard()
        {
            Func<uint[]> act = () => ((uint)int.MaxValue + 1).AsRange(0u).ToArray();
    
            act.Should().Throw<ArgumentOutOfRangeException>();
        }
    
        // CONTROL: the largest valid range still works after tightening the guard.
        [Fact]
        public void AsRange_UintOverload_LargestValidRange_Works()
        {
            var range = ((uint)int.MaxValue).AsRange(0u);
            using var enumerator = range.GetEnumerator();
            enumerator.MoveNext().Should().BeTrue();
            enumerator.Current.Should().Be(0u);
        }
    
        #endregion
    
        #region ToArrayAsync(uint) (ExtensionMethods.cs)
    
        // DEFECT (default padding): when the enumerable produced fewer items than the requested size,
        // the method returned a full-length array padded with default values instead of just the items
        // produced. GetHead inherited this padding via Head.
        [Fact]
        public async Task ToArrayAsync_FewerItemsThanSize_ReturnsOnlyProducedItems()
        {
            var result = await AsAsyncEnumerable([1, 2]).ToArrayAsync(5);

            result.Should().Equal(1, 2);
        }

        // CONTROL: when the enumerable yields at least 'size' items, the method still truncates to size.
        [Fact]
        public async Task ToArrayAsync_MoreItemsThanSize_Truncates()
        {
            var result = await AsAsyncEnumerable([1, 2, 3, 4, 5]).ToArrayAsync(2);

            result.Should().Equal(1, 2);
        }

        static async IAsyncEnumerable<T> AsAsyncEnumerable<T>(T[] items)
        {
            foreach (var item in items) {
                await Task.Yield();
                yield return item;
            }
        }
    
        #endregion
    
        #region GetVectorisedFeatures (ExtensionMethods.DataTable.cs)
    
        // DEFECT (swapped AsRange arguments): the batched label fetch called rowIndex.AsRange(len)
        // instead of len.AsRange(rowIndex). AsRange(count, start) treats the receiver as the count, so
        // block 0 produced an EMPTY index list (first-labelled-row IndexOutOfRangeException) and later
        // blocks fetched labels from the wrong offsets. The row count here (1100) deliberately spans
        // more than one vectorisation block (default block size 1024) so both the empty-block-0 path
        // and the misaligned-later-blocks path are covered.
        [Fact]
        public async Task GetVectorisedFeatures_WithTargetColumn_LabelsAndFeaturesMatchRowsInOrder()
        {
            var builder = _context.CreateTableBuilder();
            builder.CreateColumn(BrightDataType.Float, "val");
            builder.CreateColumn(BrightDataType.String, "cls").MetaData.SetTarget(true);
            const int rowCount = 1100;
            for (var i = 0; i < rowCount; i++)
                builder.AddRow((float)i, $"label_{i}");
            using var table = await builder.BuildInMemory();
    
            var labels = new List<string>();
            var features = new List<float>();
            await foreach (var (numeric, label) in table.GetVectorisedFeatures(false)) {
                labels.Add(label!);
                features.Add(numeric[0]);
            }
    
            labels.Should().HaveCount(rowCount);
            labels.Should().Equal(Enumerable.Range(0, rowCount).Select(i => $"label_{i}"),
                "each vectorised feature must carry its own row's label, in row order");
            features.Should().Equal(Enumerable.Range(0, rowCount).Select(i => (float)i));
        }
    
        // CONTROL: with no target column the same enumeration must still yield every feature row and
        // null labels (the targetColumn-is-null path).
        [Fact]
        public async Task GetVectorisedFeatures_WithoutTargetColumn_YieldsAllRowsWithNullLabels()
        {
            var builder = _context.CreateTableBuilder();
            builder.CreateColumn(BrightDataType.Float, "val");
            for (var i = 0; i < 10; i++)
                builder.AddRow((float)i);
            using var table = await builder.BuildInMemory();
    
            var count = 0;
            await foreach (var (_, label) in table.GetVectorisedFeatures(false)) {
                label.Should().BeNull();
                ++count;
            }
    
            count.Should().Be(10);
        }
    
        #endregion
    
        #region Fold (ExtensionMethods.DataTable.cs)

        // DEFECT (remainder rows dropped): foldSize = RowCount / k truncates, so RowCount % k rows
        // are placed in no fold at all and are never used for validation. With 10 rows and k = 3
        // only 9 rows are ever validated; in k-fold cross-validation every row should appear in
        // exactly one validation fold.
        [Fact]
        public async Task Fold_WhenRowsDoNotDivideEvenly_EveryRowShouldBeValidatedExactlyOnce()
        {
            var builder = _context.CreateTableBuilder();
            builder.CreateColumn(BrightDataType.Int, "v");
            for (var i = 0; i < 10; i++)
                builder.AddRow(i);
            using var table = await builder.BuildInMemory();

            var validated = new List<int>();
            await foreach (var (training, validation) in table.Fold(3, shuffle: false)) {
                using (training) using (validation) {
                    validated.AddRange(await validation.GetColumn<int>(0).ToArray());
                }
            }

            // Every row 0..9 should appear in exactly one validation fold across the k folds
            validated.OrderBy(x => x).ToArray().Should().Equal(Enumerable.Range(0, 10).ToArray());
        }

        #endregion

        #region BrightDataContext properties (BrightDataContext.cs)

        // HARDENING (mixed raw/Lazy storage): the property map used to hold a mix of plain values (Set)
        // and Lazy wrappers (Get with a creator), so a Set that replaced a Lazy and a Get that read a
        // raw value both took different unwrapping paths. Storage is now always a plain value, so Set
        // simply overwrites and every read path is identical.
        [Fact]
        public void Set_AfterLazyGet_OverwritesAndReturnsNewValue()
        {
            _context.Get("mixed", () => "created");

            _context.Set("mixed", "replaced").Should().Be("replaced");
            _context.Get<string>("mixed").Should().Be("replaced");
        }

        // DEFECT (exception poisoning): a defaultValueCreator that threw used to leave a faulted Lazy
        // in the property map, so every later call re-threw the cached exception forever. A failed
        // creation must leave no entry behind, and a later successful call must work.
        [Fact]
        public void GetWithCreator_ThrowingCreator_LeavesNoEntryBehind()
        {
            Func<string> throwing = () => throw new InvalidOperationException("boom");

            var act = () => _context.Get("faulty", throwing);
            act.Should().Throw<InvalidOperationException>();

            _context.TryGet<string>("faulty", out _).Should().BeFalse("a failed creation must not leave a cached entry");
            _context.Get("faulty", () => "ok").Should().Be("ok");
        }

        // CONTROL: the lazy-creation fast path still caches - the creator runs only once.
        [Fact]
        public void GetWithCreator_CreatesOnce()
        {
            var calls = 0;

            _context.Get("once", () => { ++calls; return 42; }).Should().Be(42);
            _context.Get("once", () => { ++calls; return -1; }).Should().Be(42);

            calls.Should().Be(1);
        }

        #endregion

        #region Aggregate (ExtensionMethods.cs)

        // HARDENING (review finding): the switch previously ended in a bare NotImplementedException
        // with no context. All defined AggregationType values are handled, so the fallback is only
        // reachable via an invalid cast - it now reports the offending value instead.
        [Fact]
        public void Aggregate_InvalidEnumValue_ThrowsDescriptiveException()
        {
            var act = () => ((AggregationType)99).Aggregate(new float[] { 1f, 2f });

            act.Should().Throw<ArgumentOutOfRangeException>()
                .Which.ParamName.Should().Be("operation");
        }

        // CONTROL: every defined AggregationType value is handled without throwing.
        [Fact]
        public void Aggregate_AllDefinedValues_AreHandled()
        {
            var data = new float[] { 1f, 2f, 3f };

            AggregationType.Sum.Aggregate(data).Should().Be(6f);
            AggregationType.Average.Aggregate(data).Should().Be(2f);
            AggregationType.Max.Aggregate(data).Should().Be(3f);
            AggregationType.Min.Aggregate(data).Should().Be(1f);
        }

        #endregion
    }
}
