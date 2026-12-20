using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace BrightData.Types.Helper
{
    /// <summary>
    /// Fixed size array helper methods
    /// </summary>
    internal static class SortedArrayHelper
    {
        /// <summary>
        /// Inserts a value into the sorted run formed by the first <paramref name="currSize"/> elements
        /// of <paramref name="values"/>, keeping the run ordered by <see cref="IHaveSingleIndex.Index"/>.
        /// </summary>
        /// <typeparam name="V">Type of value to store</typeparam>
        /// <param name="currSize">Number of elements currently forming the sorted run</param>
        /// <param name="value">The value to insert</param>
        /// <param name="values">
        /// Span with at least <c>currSize + 1</c> slots. The slot at index <c>currSize</c> acts as the
        /// spare destination for the shuffle (callers typically append <paramref name="value"/> to the
        /// underlying collection first, then pass the full span with the old count as
        /// <paramref name="currSize"/>); it is always overwritten.
        /// </param>
        /// <remarks>
        /// Duplicate indices are allowed: a value whose index equals an existing index is inserted
        /// after the existing element.
        /// </remarks>
        internal static void InsertIndexed<V>(uint currSize, V value, Span<V> values)
            where V : unmanaged, IHaveSingleIndex
        {
            var size = (int)currSize;
            var index = value.Index;

            // use binary search to find the insertion position
            int left = 0,
                right = size - 1,
                insertPosition = size
            ;
            while (left <= right) {
                var mid = left + (right - left) / 2;
                if (values[mid].Index > index) {
                    insertPosition = mid;
                    right = mid - 1;
                }
                else {
                    left = mid + 1;
                }
            }

            if (insertPosition != size) {
                // shuffle to make room; the shuffle overwrites the spare slot at index currSize
                var vf = values[insertPosition..size];
                vf.CopyTo(values.Slice(insertPosition+1, vf.Length));
            }

            // insert the item
            values[insertPosition] = value;
        }

        /// <summary>
        /// Inserts a value and weight into an ascending sorted pair of arrays, keeping both ordered by weight.
        /// </summary>
        /// <typeparam name="V">Type of value to store</typeparam>
        /// <typeparam name="W">Type of weight to sort by</typeparam>
        /// <param name="enforceUnique">True to reject the element if an element with the same value and weight already exists</param>
        /// <param name="currSize">Number of elements currently stored</param>
        /// <param name="maxSize">Maximum number of elements the arrays can hold</param>
        /// <param name="value">The value to insert</param>
        /// <param name="weight">The weight to insert</param>
        /// <param name="values">Span of values with at least <paramref name="maxSize"/> slots</param>
        /// <param name="weights">Span of weights with at least <paramref name="maxSize"/> slots</param>
        /// <returns>True if the element was inserted</returns>
        /// <remarks>
        /// Weights must not be NaN: every comparison involving NaN is false, which would silently break
        /// the sorted invariant and the binary search.
        /// </remarks>
        internal static bool InsertIntoAscending<V, W>(bool enforceUnique, uint currSize, uint maxSize, V value, W weight, Span<V> values, Span<W> weights)
            where V : IComparable<V>
            where W : unmanaged, INumber<W>, IMinMaxValue<W>
        {
            var size = (int)currSize;
            var isFull = size == maxSize;

            // check to see if it should be inserted - when the array is full, the incoming weight must be
            // strictly better (smaller) than the worst stored weight; an equal weight is rejected even when
            // enforceUnique is false, so the element first stored at that weight is kept
            if (isFull && weights[size - 1] <= weight)
                return false;

            // special case for size 1: with a single slot there is nothing to search or shuffle. The full
            // check above has already rejected any weight that is not strictly better than the stored one,
            // so an equal value+weight pair can never reach here - the incoming element simply replaces it
            if (maxSize == 1) {
                weights[0] = weight;
                values[0] = value;
                return true;
            }

            // use binary search to find the insertion position
            int left = 0,
                right = size - 1,
                insertPosition = size
            ;
            while (left <= right) {
                var mid = left + (right - left) / 2;
                if (weights[mid] > weight) {
                    insertPosition = mid;
                    right = mid - 1;
                }
                else {
                    // check for an existing weight/value
                    if (enforceUnique && weights[mid] == weight && values[mid].CompareTo(value) == 0)
                        return false;
                    left = mid + 1;
                }
            }

            if (enforceUnique) {
                // check if the same element already exists in the left partition; the binary search
                // guarantees every element at or after insertPosition has a strictly greater weight,
                // so a duplicate can only exist among the equal-weight elements before it
                for (var i = insertPosition - 1; i >= 0; i--) {
                    if (weights[i] < weight)
                        break;
                    if (values[i].CompareTo(value) == 0)
                        return false;
                }
            }

            if (insertPosition == size) {
                // there is no room left - defensive only; unreachable when the array is full because
                // the full check above already rejects any weight that is not strictly better than
                // the worst stored weight
                if (isFull)
                    return false;
            }
            else {
                // shuffle to make room
                ShiftRight(isFull, insertPosition, size, values, weights);
            }

            // insert the item
            values[insertPosition] = value;
            weights[insertPosition] = weight;
            return true;
        }

        /// <summary>
        /// Inserts a value and weight into a descending sorted pair of arrays, keeping both ordered by weight.
        /// </summary>
        /// <typeparam name="V">Type of value to store</typeparam>
        /// <typeparam name="W">Type of weight to sort by</typeparam>
        /// <param name="enforceUnique">True to reject the element if an element with the same value and weight already exists</param>
        /// <param name="currSize">Number of elements currently stored</param>
        /// <param name="maxSize">Maximum number of elements the arrays can hold</param>
        /// <param name="value">The value to insert</param>
        /// <param name="weight">The weight to insert</param>
        /// <param name="values">Span of values with at least <paramref name="maxSize"/> slots</param>
        /// <param name="weights">Span of weights with at least <paramref name="maxSize"/> slots</param>
        /// <returns>True if the element was inserted</returns>
        /// <remarks>
        /// Weights must not be NaN: every comparison involving NaN is false, which would silently break
        /// the sorted invariant and the binary search.
        /// </remarks>
        internal static bool InsertIntoDescending<V, W>(bool enforceUnique, uint currSize, uint maxSize, V value, W weight, Span<V> values, Span<W> weights)
            where V : IComparable<V>
            where W : unmanaged, INumber<W>, IMinMaxValue<W>
        {
            var size = (int)currSize;
            var isFull = size == maxSize;

            // check to see if it should be inserted - when the array is full, the incoming weight must be
            // strictly better (larger) than the worst stored weight; an equal weight is rejected even when
            // enforceUnique is false, so the element first stored at that weight is kept
            if (isFull && weights[size - 1] >= weight)
                return false;

            // special case for size 1: with a single slot there is nothing to search or shuffle. The full
            // check above has already rejected any weight that is not strictly better than the stored one,
            // so an equal value+weight pair can never reach here - the incoming element simply replaces it
            if (maxSize == 1) {
                weights[0] = weight;
                values[0] = value;
                return true;
            }

            // use binary search to find the insertion position
            int left = 0,
                right = size - 1,
                insertPosition = size
            ;
            while (left <= right) {
                var mid = left + (right - left) / 2;
                if (weights[mid] < weight) {
                    insertPosition = mid;
                    right = mid - 1;
                }
                else {
                    // check for an existing weight/value
                    if (enforceUnique && weights[mid] == weight && values[mid].CompareTo(value) == 0)
                        return false;
                    left = mid + 1;
                }
            }

            if (enforceUnique) {
                // check if the same element already exists in the left partition; the binary search
                // guarantees every element at or after insertPosition has a strictly smaller weight,
                // so a duplicate can only exist among the equal-weight elements before it
                for (var i = insertPosition - 1; i >= 0; i--) {
                    if (weights[i] > weight)
                        break;
                    if (values[i].CompareTo(value) == 0)
                        return false;
                }
            }

            if (insertPosition == size) {
                // there is no room left - defensive only; unreachable when the array is full because
                // the full check above already rejects any weight that is not strictly better than
                // the worst stored weight
                if (isFull)
                    return false;
            }
            else {
                // shuffle to make room
                ShiftRight(isFull, insertPosition, size, values, weights);
            }

            // insert the item
            values[insertPosition] = value;
            weights[insertPosition] = weight;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void ShiftRight<V, W>(bool isFull, int fromPosition, int size, Span<V> values, Span<W> weights)
        {
            var len = size - fromPosition;
            var cs = isFull ? len - 1 : len;
            var vf = values.Slice(fromPosition, cs);
            vf.CopyTo(values.Slice(fromPosition+1, vf.Length));
            var wf = weights.Slice(fromPosition, cs);
            wf.CopyTo(weights.Slice(fromPosition+1, wf.Length));
        }
        
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void RemoveAt<V, W>(int index, Span<V> values, Span<W> weights)
        {
            values[(index + 1)..].CopyTo(values[index..]);
            weights[(index + 1)..].CopyTo(weights[index..]);
        }
    }
}
