using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using BrightData.Types.Helper;

namespace BrightData.Types
{
    /// <summary>
    /// Sorted array of items that have a single index
    /// The index of each item is the sort key
    /// </summary>
    /// <remarks>
    /// Duplicate indices are allowed: adding a value whose index equals that of an existing item
    /// keeps both items, with the new one inserted after the existing one. Because lookups use
    /// binary search, <see cref="Find(uint)"/> and <see cref="TryFind(uint, out T)"/> may return
    /// any one of the items sharing a duplicated index.
    /// </remarks>
    /// <param name="capacity">Initial capacity of the underlying storage; the array grows beyond it as needed</param>
    /// <typeparam name="T"></typeparam>
    public class IndexedSortedArray<T>(int capacity = 0) : IHaveSize, IHaveIndices
        where T: unmanaged, IHaveSingleIndex
    {
        /// <summary>
        /// Compares stored items against a target index. A ref struct so the lookup key never
        /// allocates: it binds to the generic Span BinarySearch overload without boxing.
        /// </summary>
        readonly ref struct Comparer(uint index) : IComparable<T>
        {
            public int CompareTo(T other) => index.CompareTo(other.Index);
        }
        readonly List<T> _values = new(capacity);

        /// <summary>
        /// Read only span of values, kept in index order
        /// </summary>
        public ReadOnlySpan<T> Values => CollectionsMarshal.AsSpan(_values);

        /// <summary>
        /// Mutable span of values - internal use only, since writing through it out of order would
        /// break the sorted invariant that lookups rely on
        /// </summary>
        internal Span<T> ValuesMutable => CollectionsMarshal.AsSpan(_values);

        /// <summary>
        /// Enumerable of indices, in index order
        /// </summary>
        public IEnumerable<uint> Indices
        {
            get
            {
                for (var i = 0; i < _values.Count; i++)
                    yield return _values[i].Index;
            }
        }

        /// <inheritdoc />
        public uint Size => (uint)_values.Count;

        /// <summary>
        /// Returns an item at the specified position
        /// </summary>
        /// <param name="position"></param>
        /// <returns></returns>
        public T this[int position] => _values[position];

        /// <summary>
        /// Returns an item at the specified position
        /// </summary>
        /// <param name="position"></param>
        /// <returns></returns>
        /// <exception cref="ArgumentOutOfRangeException">The position is outside the array</exception>
        public T this[uint position] => position < (uint)_values.Count
            ? _values[(int)position]
            : throw new ArgumentOutOfRangeException(nameof(position));

        /// <summary>
        /// Adds a new value
        /// </summary>
        /// <param name="value"></param>
        public void Add(T value)
        {
            _values.Add(value);
            if (_values.Count > 1)
                SortedArrayHelper.InsertIndexed((uint)(_values.Count - 1), value, ValuesMutable);
        }

        /// <summary>
        /// Finds an item based on index
        /// </summary>
        /// <param name="itemIndex"></param>
        /// <returns>A reference to the item, or a null reference if no item with the specified
        /// index exists - check the result with <c>Unsafe.IsNullRef</c> before dereferencing it</returns>
        /// <remarks>
        /// The returned reference points into the internal storage of the underlying list and is
        /// invalidated by any later <see cref="Add(T)"/> that forces that storage to grow: mutating
        /// through a reference held across such an add has no effect on the stored item. Use the
        /// reference immediately after the lookup.
        /// </remarks>
        public ref T Find(uint itemIndex)
        {
            var arrayIndex = ValuesMutable.BinarySearch(new Comparer(itemIndex));
            if (arrayIndex >= 0)
                return ref ValuesMutable[arrayIndex];
            return ref Unsafe.NullRef<T>();
        }

        /// <summary>
        /// Tries to find an item based on index
        /// </summary>
        /// <param name="itemIndex"></param>
        /// <param name="value">When this method returns, contains the item with the specified
        /// index, or the default value if no such item exists</param>
        /// <returns>True if an item with the specified index was found</returns>
        public bool TryFind(uint itemIndex, out T value)
        {
            var arrayIndex = ValuesMutable.BinarySearch(new Comparer(itemIndex));
            if (arrayIndex >= 0) {
                value = _values[arrayIndex];
                return true;
            }
            value = default;
            return false;
        }
    }
}