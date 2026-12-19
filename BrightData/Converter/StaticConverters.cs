using System;
using System.Globalization;
using BrightData.Helper;

namespace BrightData.Converter
{
    /// <summary>
    /// Static methods to create converters
    /// </summary>
    /// <remarks>
    /// Supported target types: bool, sbyte, byte, short, ushort, int, uint, long,
    /// ulong, float, double, decimal and string. Enum source types are supported by
    /// the generic <see cref="GetConverter{TF, TT}"/> overload, which rebuilds the
    /// converter against the enum type (enums share their underlying type's memory
    /// layout); enum target types are not supported — convert to the underlying type
    /// instead. Char and DateTime targets are intentionally excluded: string
    /// conversion is handled at the buffer level by ToStringBuffer, and scalar
    /// char/DateTime conversions have ambiguous semantics. Value conversion failures
    /// throw <see cref="ConversionException"/>; unsupported type pairs throw
    /// <see cref="NotImplementedException"/> when the converter is created.
    /// </remarks>
    public static class StaticConverters
    {
        internal static ICanConvert ConvertToBoolean(Type type)
        {
            var typeCode = Type.GetTypeCode(type);
            if(typeCode == TypeCode.Boolean)
                return new NopConverter<bool>();
            if(typeCode == TypeCode.SByte)
                return new ConvertToBoolean<sbyte>();
            if(typeCode == TypeCode.Byte)
                return new ConvertToBoolean<byte>();
            if(typeCode == TypeCode.Single)
                return new ConvertToBoolean<float>();
            if(typeCode == TypeCode.Double)
                return new ConvertToBoolean<double>();
            if(typeCode == TypeCode.Decimal)
                return new ConvertToBoolean<decimal>();
            if(typeCode == TypeCode.Int16)
                return new ConvertToBoolean<short>();
            if(typeCode == TypeCode.Int32)
                return new ConvertToBoolean<int>();
            if(typeCode == TypeCode.Int64)
                return new ConvertToBoolean<long>();
            if(typeCode == TypeCode.UInt16)
                return new ConvertToBoolean<ushort>();
            if(typeCode == TypeCode.UInt32)
                return new ConvertToBoolean<uint>();
            if(typeCode == TypeCode.UInt64)
                return new ConvertToBoolean<ulong>();
            throw new NotImplementedException($"Could not create ConvertToBoolean for type {type}");
        }

        /// <summary>
        /// Creates a converter from typeFrom to typeTo
        /// </summary>
        /// <param name="typeFrom">Source type</param>
        /// <param name="typeTo">Target type</param>
        /// <returns>A converter from typeFrom to typeTo</returns>
        /// <exception cref="NotImplementedException">The type pair is not supported</exception>
        public static ICanConvert GetConverter(Type typeFrom, Type typeTo)
        {
            return Type.GetTypeCode(typeTo) switch {
                TypeCode.Boolean => ConvertToBoolean(typeFrom),
                TypeCode.SByte   => GenericTypeMapping.ConvertToSignedByte(typeFrom),
                TypeCode.Byte    => GenericTypeMapping.ConvertToByte(typeFrom),
                TypeCode.Int16   => GenericTypeMapping.ConvertToShort(typeFrom),
                TypeCode.UInt16  => GenericTypeMapping.ConvertToUShort(typeFrom),
                TypeCode.Int32   => GenericTypeMapping.ConvertToInt(typeFrom),
                TypeCode.UInt32  => GenericTypeMapping.ConvertToUInt(typeFrom),
                TypeCode.Int64   => GenericTypeMapping.ConvertToLong(typeFrom),
                TypeCode.UInt64  => GenericTypeMapping.ConvertToULong(typeFrom),
                TypeCode.Single  => GenericTypeMapping.ConvertToFloat(typeFrom),
                TypeCode.Double  => GenericTypeMapping.ConvertToDouble(typeFrom),
                TypeCode.Decimal => GenericTypeMapping.ConvertToDecimal(typeFrom),
                TypeCode.String  => GenericTypeMapping.ConvertToString(typeFrom),
                _                => throw new NotImplementedException($"Could not create type mapping for {typeFrom} to {typeTo}")
            };
        }

        /// <summary>
        /// Creates a typed converter from TF to TT
        /// </summary>
        /// <typeparam name="TF">Source type</typeparam>
        /// <typeparam name="TT">Target type</typeparam>
        /// <returns>A converter from TF to TT</returns>
        /// <exception cref="NotImplementedException">The type pair is not supported</exception>
        /// <remarks>
        /// Type.GetTypeCode maps enums to their underlying type's code, so for enum TF
        /// or TT the type-based factory returns a converter for the underlying type,
        /// which cannot satisfy ICanConvert&lt;TF, TT&gt;. This overload rebuilds the
        /// converter against TF, or for enum target types converts through the
        /// underlying type and reinterprets the result as the enum.
        /// </remarks>
        public static ICanConvert<TF, TT> GetConverter<TF, TT>() where TF : notnull where TT : notnull
        {
            var converter = GetConverter(typeof(TF), typeof(TT));
            if (converter is ICanConvert<TF, TT> typed)
                return typed;
            if (typeof(TT).IsEnum)
                return CreateEnumTargetConverter<TF, TT>();
            if (typeof(TF).IsEnum)
                return CreateEnumSourceConverter<TF, TT>();
            throw new ConversionException($"Could not create a converter from {typeof(TF)} to {typeof(TT)}");
        }

        /// <summary>
        /// Creates a converter to an enum target type by converting through the
        /// enum's underlying type and reinterpreting the result as the enum
        /// </summary>
        static ICanConvert<TF, TT> CreateEnumTargetConverter<TF, TT>() where TF : notnull where TT : notnull
        {
            var underlyingType = Enum.GetUnderlyingType(typeof(TT));
            return new CustomConversionFunction<TF, TT>(x =>
            {
                try
                {
                    var value = System.Convert.ChangeType(x, underlyingType, CultureInfo.InvariantCulture);
                    return (TT)System.Enum.ToObject(typeof(TT), value);
                }
                catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
                {
                    throw new ConversionException($"Could not convert {x} of type {typeof(TF)} to {typeof(TT)}", ex);
                }
            });
        }

        /// <summary>
        /// Creates a converter from an enum source type. The ConvertToX converters
        /// dispatch on Type.GetTypeCode — which maps enums to their underlying type's
        /// code — and read values via Unsafe.As, which is layout safe for enums, so
        /// the same converters work when built against the enum type itself.
        /// ConvertToBoolean requires INumber&lt;T&gt; (enums do not implement it), so
        /// enum to bool uses Convert.ToBoolean semantics instead. The casts through
        /// object are validated at runtime by the type code switch.
        /// </summary>
        static ICanConvert<TF, TT> CreateEnumSourceConverter<TF, TT>() where TF : notnull where TT : notnull
        {
            return Type.GetTypeCode(typeof(TT)) switch
            {
                TypeCode.Boolean   => (ICanConvert<TF, TT>)(object)new CustomConversionFunction<TF, bool>(x => System.Convert.ToBoolean(x)),
                TypeCode.SByte     => (ICanConvert<TF, TT>)(object)new ConvertToSignedByte<TF>(),
                TypeCode.Byte      => (ICanConvert<TF, TT>)(object)new ConvertToByte<TF>(),
                TypeCode.Int16     => (ICanConvert<TF, TT>)(object)new ConvertToShort<TF>(),
                TypeCode.UInt16    => (ICanConvert<TF, TT>)(object)new ConvertToUShort<TF>(),
                TypeCode.Int32     => (ICanConvert<TF, TT>)(object)new ConvertToInt<TF>(),
                TypeCode.UInt32    => (ICanConvert<TF, TT>)(object)new ConvertToUInt<TF>(),
                TypeCode.Int64     => (ICanConvert<TF, TT>)(object)new ConvertToLong<TF>(),
                TypeCode.UInt64    => (ICanConvert<TF, TT>)(object)new ConvertToULong<TF>(),
                TypeCode.Single    => (ICanConvert<TF, TT>)(object)new ConvertToFloat<TF>(),
                TypeCode.Double    => (ICanConvert<TF, TT>)(object)new ConvertToDouble<TF>(),
                TypeCode.Decimal   => (ICanConvert<TF, TT>)(object)new ConvertToDecimal<TF>(),
                TypeCode.String    => (ICanConvert<TF, TT>)(object)new ConvertToString<TF>(),
                _ => throw new NotImplementedException($"Could not create type mapping for {typeof(TF)} to {typeof(TT)}")
            };
        }
    }
}