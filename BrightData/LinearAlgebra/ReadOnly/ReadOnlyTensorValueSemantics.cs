using System;
using System.Numerics;
using CommunityToolkit.HighPerformance.Buffers;

namespace BrightData.LinearAlgebra.ReadOnly
{
    /// <summary>
    /// Value semantics (equality and hash code) shared by all read only tensor types (vectors, matrices, 3D and 4D tensors).
    /// Equality compares the tensor shape (using the shape key supplied by each tensor type) followed by the values;
    /// the hash code combines the shape dimensions with the values.
    /// </summary>
    /// <remarks>
    /// Values are normalised when hashing so that the hash code stays consistent with <see cref="Equals(TT?)"/>:
    /// negative zero is hashed as positive zero (equality uses the equality operator, where 0 == -0), and NaN is
    /// hashed as the canonical NaN (any NaN value equals any other).
    /// Spans are obtained via GetSpan so that wrapper backed tensors (for example matrices sliced from a 3D tensor)
    /// are compared without allocating copies wherever the underlying memory is contiguous.
    /// Equality is always routed through the tensor's typed Equals / GetHashCode implementations - this helper
    /// deliberately does not override Equals(object), because the old ReadOnlyValueSemantics object overload only
    /// ever matched other semantics wrappers, which was dead and misleading code.
    /// </remarks>
    /// <typeparam name="T">Element type</typeparam>
    /// <typeparam name="TT">Read only tensor type</typeparam>
    internal class ReadOnlyTensorValueSemantics<T, TT>
        where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
        where TT : IReadOnlyTensor<T>
    {
        readonly TT _obj;
        readonly Func<TT, (uint, uint, uint, uint)> _shapeKey;
        readonly Lazy<int> _hashCode;

        internal ReadOnlyTensorValueSemantics(TT obj, Func<TT, (uint, uint, uint, uint)> shapeKey)
        {
            _obj = obj ?? throw new ArgumentNullException(nameof(obj));
            _shapeKey = shapeKey ?? throw new ArgumentNullException(nameof(shapeKey));
            _hashCode = new Lazy<int>(() => {
                var hash = new HashCode();
                var (d0, d1, d2, d3) = _shapeKey(_obj);
                hash.Add(d0);
                hash.Add(d1);
                hash.Add(d2);
                hash.Add(d3);
                var temp = SpanOwner<T>.Empty;
                var span = _obj.GetSpan(ref temp, out var wasTempUsed);
                try {
                    for (var i = 0; i < span.Length; i++) {
                        var value = span[i] + T.Zero; // normalise -0 to +0 so hashing matches equality
                        if (T.IsNaN(value))
                            value = T.NaN; // normalise NaN payloads so hashing matches equality
                        hash.Add(value);
                    }
                }
                finally {
                    if (wasTempUsed)
                        temp.Dispose();
                }
                return hash.ToHashCode();
            });
        }

        /// <summary>
        /// Compares the shape and values of this tensor with another tensor
        /// </summary>
        /// <param name="other">Other tensor</param>
        public bool Equals(TT? other)
        {
            if (other is null)
                return false;
            if (ReferenceEquals(_obj, other))
                return true;
            if (!_shapeKey(_obj).Equals(_shapeKey(other)))
                return false;
            SpanOwner<T> temp1 = SpanOwner<T>.Empty, temp2 = SpanOwner<T>.Empty;
            var span1 = _obj.GetSpan(ref temp1, out var wasTemp1Used);
            var span2 = other.GetSpan(ref temp2, out var wasTemp2Used);
            try {
                if (span1.Length != span2.Length)
                    return false;
                // Element-wise comparison that treats any NaN as equal to any other, matching the
                // normalisation used when hashing and the documented equality semantics (SequenceEqual
                // uses the equality operator, where NaN != NaN).
                for (var i = 0; i < span1.Length; i++) {
                    var a = span1[i];
                    var b = span2[i];
                    if (a != b && !(T.IsNaN(a) && T.IsNaN(b)))
                        return false;
                }
                return true;
            }
            finally {
                if (wasTemp1Used)
                    temp1.Dispose();
                if (wasTemp2Used)
                    temp2.Dispose();
            }
        }

        /// <inheritdoc />
        public override bool Equals(object? obj) => obj is ReadOnlyTensorValueSemantics<T, TT> other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() => _hashCode.Value;

        /// <inheritdoc />
        public override string ToString() => $"{typeof(TT).Name} (Size: {_obj.Size})";
    }
}