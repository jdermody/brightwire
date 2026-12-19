using System;
using System.Runtime.CompilerServices;

namespace BrightData.Converter
{
    /// <summary>
    /// Converter base class
    /// </summary>
    /// <typeparam name="T">Source type</typeparam>
    /// <remarks>
    /// The Get* helpers reinterpret a value's memory as another type via
    /// <see cref="Unsafe.As{TFrom,TTo}(ref TFrom)"/>. They are only valid when the
    /// compile-time type argument T has the same memory layout as the requested target
    /// type: callers must dispatch on <see cref="Type.GetTypeCode(Type)"/> first and
    /// select the helper matching T's type code, as the ConvertToX constructors do.
    /// Enumerations are safe because an enum always shares the memory layout of its
    /// underlying type, and Type.GetTypeCode maps enums to their underlying type's code.
    /// </remarks>
    internal abstract class ConverterBase<T>
        where T : notnull
    {
        /// <summary>
        /// Fallback converter shared by all converters with source type T, resolved once
        /// per closed generic type. Used when no direct TypeCode-based conversion applies.
        /// </summary>
        protected static readonly GenericConverter<T> FallbackConverter = new();

        // The helpers below reinterpret memory via Unsafe.As and require T to have the
        // same layout as the target type — see the type remarks.
        protected static float GetSingle(T data)    => Unsafe.As<T, float>(ref data);
        protected static double GetDouble(T data)   => Unsafe.As<T, double>(ref data);
        protected static sbyte GetSByte(T data)     => Unsafe.As<T, sbyte>(ref data);
        protected static byte GetByte(T data)       => Unsafe.As<T, byte>(ref data);
        protected static short GetInt16(T data)     => Unsafe.As<T, short>(ref data);
        protected static ushort GetUInt16(T data)   => Unsafe.As<T, ushort>(ref data);
        protected static int GetInt32(T data)       => Unsafe.As<T, int>(ref data);
        protected static uint GetUInt32(T data)     => Unsafe.As<T, uint>(ref data);
        protected static long GetInt64(T data)      => Unsafe.As<T, long>(ref data);
        protected static ulong GetUInt64(T data)    => Unsafe.As<T, ulong>(ref data);
        protected static decimal GetDecimal(T data) => Unsafe.As<T, decimal>(ref data);

        public Type From => typeof(T);
    }
}