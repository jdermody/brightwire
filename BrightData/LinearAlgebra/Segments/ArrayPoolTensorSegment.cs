using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using CommunityToolkit.HighPerformance.Buffers;

namespace BrightData.LinearAlgebra.Segments
{
    /// <summary>
    /// A tensor segment that temporarily owns a buffer from an array pool
    /// </summary>
    public sealed class ArrayPoolTensorSegment<T> : MutableTensorSegment<T> where T: unmanaged, INumber<T>
    {
        readonly MemoryOwner<T> _memoryOwner;
        int _refCount = 0;
        // Set once any AddRef() has been taken (i.e. a tensor is viewing this segment).
        // A Release that drives the count below zero after that point means a live
        // tensor's reference was released twice - the array may be returned to the
        // pool while still in use. Counted for diagnostics/tests.
        int _hadRefs;
        static long _underflowCount;
        /// <summary>Diagnostic counter: releases that drove a refcount below zero after an AddRef had been taken.</summary>
        public static long UnderflowCount => Interlocked.Read(ref _underflowCount);
        internal static void ResetUnderflowCount() => Interlocked.Exchange(ref _underflowCount, 0);
        internal static string? FirstUnderflowStackTrace;
        internal static void ResetFirstUnderflowStackTrace() => FirstUnderflowStackTrace = null;
        // 0 = pool array still owned by this segment, 1 = already returned to the pool.
        // Guarded with Interlocked.Exchange so concurrent/duplicate Release() calls
        // can never return the same array to ArrayPool.Shared twice (which would hand
        // one live array to two segments and silently corrupt the other one's data).
        int _poolReturned;

        #if DEBUG
        static uint NextId = 0;
        static readonly uint BreakOnCreate = uint.MaxValue;
        static readonly uint BreakOnRelease = uint.MaxValue;
        readonly uint _id = Interlocked.Increment(ref NextId);
        #endif

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="data">Rented buffer from pool</param>
        public ArrayPoolTensorSegment(MemoryOwner<T> data) : base(GetBackingArray(data))
        {
            _memoryOwner = data;
            #if DEBUG
            if(_id == BreakOnCreate)
                Debugger.Break();
            #endif
        }

        /// <summary>
        /// Returns the array backing a pooled <see cref="MemoryOwner{T}"/>, guarding against native-memory-backed
        /// owners (which have no array). Those would otherwise cause a <see cref="NullReferenceException"/> in the
        /// array-based members inherited from <see cref="MutableTensorSegment{T}"/>.
        /// </summary>
        static T[] GetBackingArray(MemoryOwner<T> data) =>
            data.DangerousGetArray().Array ?? throw new NotSupportedException(
                "The MemoryOwner<T> (Parameter 'data') must be backed by an array " +
                "(e.g. one allocated via MemoryOwner<T>.Allocate). " +
                "Native-memory-backed owners are not supported by ArrayPoolTensorSegment.");

        /// <inheritdoc />
        public override void Dispose()
        {
            Release();
        }

        /// <inheritdoc />
        public override int AddRef()
        {
            Interlocked.Exchange(ref _hadRefs, 1);
            return Interlocked.Increment(ref _refCount);
        }

        /// <inheritdoc />
        public override int Release()
        {
            var ret = Interlocked.Decrement(ref _refCount);
            if (ret < 0 && _hadRefs != 0) {
                Interlocked.Increment(ref _underflowCount);
                if (FirstUnderflowStackTrace is null)
                    FirstUnderflowStackTrace = System.Environment.StackTrace;
            }
            // Return the array exactly once, when the refcount reaches zero. Releases
            // past zero (duplicate Dispose) must not touch the pool again.
            if (ret == 0 && Interlocked.Exchange(ref _poolReturned, 1) == 0)
            {
#if DEBUG
                if(_id == BreakOnRelease)
                    Debugger.Break();
#endif
                _memoryOwner.Dispose();
            }

            return ret;
        }

        /// <inheritdoc />
        public override uint Size => (uint)_memoryOwner.Length;

        /// <inheritdoc />
        public override bool IsValid => _poolReturned == 0;

        /// <inheritdoc />
        public override string SegmentType => Consts.MemoryOwnerBased;

        /// <inheritdoc />
        public override IEnumerable<T> Values
        {
            get
            {
                for (int i = 0, len = (int)Size; i < len; i++)
                    yield return _data[i];
            }
        }

        /// <inheritdoc />
        public override T[] ToNewArray() => _memoryOwner.Span.ToArray();

        /// <inheritdoc />
        public override void CopyFrom(ReadOnlySpan<T> span, uint targetOffset) => span.CopyTo(targetOffset == 0 ? _memoryOwner.Span : _memoryOwner.Span[(int)targetOffset..]);

        /// <inheritdoc />
        public override void CopyTo(INumericSegment<T> segment, uint sourceOffset, uint targetOffset)
        {
            var span = ReadOnlySpan[(int)sourceOffset..];
            var (destinationArray, offset, stride) = segment.GetUnderlyingArray();
            if (destinationArray is not null && stride == 1)
                span.CopyTo(destinationArray.AsSpan((int)(targetOffset + offset), (int)(segment.Size - targetOffset)));
            else
                segment.CopyFrom(span, targetOffset);
        }

        /// <inheritdoc />
        public override ReadOnlySpan<T> ReadOnlySpan
        {
            get
            {
                if (_poolReturned != 0)
                    throw new ObjectDisposedException(nameof(ArrayPoolTensorSegment<T>),
                        "Pooled array was returned to ArrayPool.Shared while this segment is still being read.");
                return _memoryOwner.Span;
            }
        }

        void ThrowIfReturned()
        {
            if (_poolReturned != 0)
                throw new ObjectDisposedException(nameof(ArrayPoolTensorSegment<T>),
                    "Pooled array was returned to ArrayPool.Shared while this segment is still being used.");
        }

        /// <inheritdoc />
        public override T this[int index] { get { ThrowIfReturned(); return base[index]; } set { ThrowIfReturned(); base[index] = value; } }

        /// <inheritdoc />
        public override T this[uint index] { get { ThrowIfReturned(); return base[index]; } set { ThrowIfReturned(); base[index] = value; } }

        /// <inheritdoc />
        public override T this[long index] { get { ThrowIfReturned(); return base[index]; } set { ThrowIfReturned(); base[index] = value; } }

        /// <inheritdoc />
        public override T this[ulong index] { get { ThrowIfReturned(); return base[index]; } set { ThrowIfReturned(); base[index] = value; } }
    }
}
