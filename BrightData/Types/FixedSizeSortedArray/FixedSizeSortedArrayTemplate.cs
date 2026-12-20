using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using BrightData.Types.Helper;
using System.Linq;

namespace BrightData.Types
{
    /// <summary>
    /// Fixed size sorted array of values and weights (max 1 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending1Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 1;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending1Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 1 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending1Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 1;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending1Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 2 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending2Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 2;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending2Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 2 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending2Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 2;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending2Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 3 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending3Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 3;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending3Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 3 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending3Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 3;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending3Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 4 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending4Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 4;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending4Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 4 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending4Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 4;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending4Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 5 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending5Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 5;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending5Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 5 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending5Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 5;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending5Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 6 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending6Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 6;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending6Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 6 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending6Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 6;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending6Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 7 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending7Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 7;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending7Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 7 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending7Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 7;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending7Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 8 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending8Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 8;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending8Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 8 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending8Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 8;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending8Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 9 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending9Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 9;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending9Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 9 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending9Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 9;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending9Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 10 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending10Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 10;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending10Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 10 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending10Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 10;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending10Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 11 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending11Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 11;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending11Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 11 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending11Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 11;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending11Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 12 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending12Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 12;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending12Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 12 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending12Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 12;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending12Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 13 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending13Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 13;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending13Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 13 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending13Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 13;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending13Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 14 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending14Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 14;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending14Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 14 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending14Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 14;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending14Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 15 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending15Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 15;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending15Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 15 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending15Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 15;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending15Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 16 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending16Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 16;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending16Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 16 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending16Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 16;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending16Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 17 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending17Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 17;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending17Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 17 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending17Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 17;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending17Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 18 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending18Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 18;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending18Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 18 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending18Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 18;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending18Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 19 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending19Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 19;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending19Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 19 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending19Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 19;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending19Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 20 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending20Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 20;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending20Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 20 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending20Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 20;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending20Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 21 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending21Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 21;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending21Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 21 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending21Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 21;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending21Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 22 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending22Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 22;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending22Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 22 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending22Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 22;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending22Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 23 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending23Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 23;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending23Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 23 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending23Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 23;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending23Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 24 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending24Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 24;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending24Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 24 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending24Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 24;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending24Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 25 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending25Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 25;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending25Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 25 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending25Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 25;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending25Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 26 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending26Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 26;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending26Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 26 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending26Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 26;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending26Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 27 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending27Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 27;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending27Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 27 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending27Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 27;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending27Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 28 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending28Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 28;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending28Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 28 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending28Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 28;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending28Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 29 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending29Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 29;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending29Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 29 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending29Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 29;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending29Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 30 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending30Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 30;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending30Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 30 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending30Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 30;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending30Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 31 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending31Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 31;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending31Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 31 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending31Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 31;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending31Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 32 elements)
    /// that is sorted in ascending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedAscending32Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 32;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[0] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[_size - 1] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a smaller weight.
        /// When the array is full, an element whose weight equals the worst stored weight (largest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoAscending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedAscending32Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

    /// <summary>
    /// Fixed size sorted array of values and weights (max 32 elements)
    /// that is sorted in descending order based on each weight
    /// </summary>
    /// <typeparam name="V">Type of value to store</typeparam>
    /// <typeparam name="W">Type of weight that will be used to sort</typeparam>
    public record struct FixedSizeSortedDescending32Array<V, W>() : IFixedSizeSortedArray<V, W>
        where V : IComparable<V>
        where W : unmanaged, INumber<W>, IMinMaxValue<W>
    {
        /// <summary>
        /// Max size of the array
        /// </summary>
        public const int MaxSize = 32;
        readonly byte IFixedSizeSortedArray<V, W>.MaxSize => MaxSize;

        [InlineArray(MaxSize)]
        internal struct ValueArray
        {
            public V _element0;
        }
        [InlineArray(MaxSize)]
        internal struct WeightArray
        {
            public W _element0;
        }
        ValueArray _values = new();
        WeightArray _weights = new();
        byte _size = 0;

        /// <summary>
        /// Current number of elements
        /// </summary>
        public readonly byte Size => _size;

        /// <summary>
        /// Sorted list of values
        /// </summary>
        public ReadOnlySpan<V> Values => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);

        /// <summary>
        /// Sorted list of weights
        /// </summary>
        public ReadOnlySpan<W> Weights => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);

        /// <summary>
        /// The smallest weight (W.MaxValue when the array is empty)
        /// </summary>
        public W MinWeight => _size > 0 ? Weights[_size - 1] : W.MaxValue;

        /// <summary>
        /// The largest weight (W.MinValue when the array is empty)
        /// </summary>
        public W MaxWeight => _size > 0 ? Weights[0] : W.MinValue;

        /// <summary>
        /// Tries to get the value with the smallest weight
        /// </summary>
        /// <param name="value">The value with the smallest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMinValue(out V value)
        {
            if (_size > 0) {
                value = Values[_size - 1];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Tries to get the value with the largest weight
        /// </summary>
        /// <param name="value">The value with the largest weight, if the array is not empty</param>
        /// <returns>True if the array contains at least one element</returns>
        public bool TryGetMaxValue(out V value)
        {
            if (_size > 0) {
                value = Values[0];
                return true;
            }
            value = default!;
            return false;
        }

        /// <summary>
        /// Returns a value and weight
        /// </summary>
        /// <param name="index">Index to return</param>
        public (V Value, W Weight) this[uint index]
        {
            get
            {
                if (index < Size)
                    return (Values[(int)index], Weights[(int)index]);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Enumerates the values and weights
        /// </summary>
        public IEnumerable<(V Value, W Weight)> Elements
        {
            get
            {
                for (byte i = 0; i < Size; i++)
                    yield return this[i];
            }
        }

        /// <summary>
        /// Tries to add a new element - will succeed if there aren't already max elements with a larger weight.
        /// When the array is full, an element whose weight equals the worst stored weight (smallest)
        /// is rejected even when <paramref name="enforceUnique"/> is false - the element first stored at that weight is kept.
        /// </summary>
        /// <param name="value">Value to add</param>
        /// <param name="weight">Weight to add</param>
        /// <param name="enforceUnique">True if elements should be unique - will return false if the value and weight already exists</param>
        /// <returns>True if the element was added</returns>
        public bool TryAdd(V value, W weight, bool enforceUnique = true)
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            var ret = SortedArrayHelper.InsertIntoDescending(enforceUnique, _size, MaxSize, value, weight, values, weights);
            if(ret && _size < MaxSize)
                ++_size;
            return ret;
        }

        /// <summary>
        /// Removes an element from the array
        /// </summary>
        /// <param name="index">Index of element to remove</param>
        /// <returns>The value that was removed</returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public V RemoveAt(byte index)
        {
            if(index >= _size)
                throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), _size);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), _size);
            var ret = values[index];
            SortedArrayHelper.RemoveAt(index, values, weights);
            // zero the vacated trailing slot so that removed values (which may be reference types) don't stay alive
            values[_size - 1] = default!;
            weights[_size - 1] = default;
            --_size;
            return ret;
        }

        /// <summary>
        /// Clears the array, removing all elements
        /// </summary>
        public void Clear()
        {
            var values = MemoryMarshal.CreateSpan(ref Unsafe.As<ValueArray, V>(ref Unsafe.AsRef(ref _values)), MaxSize);
            var weights = MemoryMarshal.CreateSpan(ref Unsafe.As<WeightArray, W>(ref Unsafe.AsRef(ref _weights)), MaxSize);
            // zero every slot (not just the active ones) so that values which may be reference types don't stay alive
            values.Clear();
            weights.Clear();
            _size = 0;
        }

        /// <summary>
        /// Checks if the array contains the specified value
        /// </summary>
        /// <param name="value">Value to search for</param>
        /// <returns>True if the value exists in the array</returns>
        public bool Contains(V value)
        {
            for (byte i = 0; i < Size; i++)
                if (Values[i].CompareTo(value) == 0)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether two arrays hold the same values and weights in the same order
        /// </summary>
        /// <param name="other">Array to compare with</param>
        /// <returns>True if the arrays are equal</returns>
        public bool Equals(FixedSizeSortedDescending32Array<V, W> other)
        {
            if (_size != other._size)
                return false;
            var values = Values;
            var otherValues = other.Values;
            var weights = Weights;
            var otherWeights = other.Weights;
            for (var i = 0; i < _size; i++) {
                if (!EqualityComparer<V>.Default.Equals(values[i], otherValues[i]))
                    return false;
                if (!EqualityComparer<W>.Default.Equals(weights[i], otherWeights[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a hash code from the values and weights currently stored in the array
        /// </summary>
        /// <returns>A hash code for the array contents</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_size);
            var values = Values;
            var weights = Weights;
            for (var i = 0; i < _size; i++) {
                hash.Add(values[i]);
                hash.Add(weights[i]);
            }
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString() => string.Join(", ", Elements.Select(x => $"{x.Value}|{x.Weight}"));
    }

}