using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace BrightData.Converter
{
    /// <summary>
    /// Converts to signed byte
    /// </summary>
    /// <typeparam name="T">Source type</typeparam>
    /// <remarks>
    /// Floating-point and decimal sources are rounded using System.Convert rounding:
    /// midpoints round to the nearest even value (2.5 becomes 2, 3.5 becomes 4).
    /// Values outside the sbyte range — including byte values above 127 — throw a
    /// <see cref="ConversionException"/>. String sources are parsed using
    /// <see cref="CultureInfo.InvariantCulture"/>.
    /// </remarks>
    internal class ConvertToSignedByte<T> : ConverterBase<T>, ICanConvert<T, sbyte>
        where T : notnull
    {
        readonly Func<T, sbyte> _converter;

        public ConvertToSignedByte()
        {
            var typeCode = Type.GetTypeCode(typeof(T));
            _converter = typeCode switch
            {
                TypeCode.String  => FromString,
                TypeCode.Single  => FromSingle,
                TypeCode.Double  => FromDouble,
                TypeCode.SByte   => GetSByte,
                TypeCode.Byte    => FromByte,
                TypeCode.Int16   => FromInt16,
                TypeCode.UInt16  => FromUInt16,
                TypeCode.Int32   => FromInt32,
                TypeCode.UInt32  => FromUInt32,
                TypeCode.Int64   => FromInt64,
                TypeCode.UInt64  => FromUInt64,
                TypeCode.Decimal => FromDecimal,
                _                => ConvertGeneric,
            };
        }

        static sbyte FromString(T str) => sbyte.Parse(Unsafe.As<T, string>(ref str), CultureInfo.InvariantCulture);
        static sbyte FromSingle(T data) => System.Convert.ToSByte(GetSingle(data));
        static sbyte FromDouble(T data) => System.Convert.ToSByte(GetDouble(data));
        static sbyte FromDecimal(T data) => System.Convert.ToSByte(GetDecimal(data));
        static sbyte FromByte(T data) => System.Convert.ToSByte(GetByte(data));
        static sbyte FromInt16(T data) => System.Convert.ToSByte(GetInt16(data));
        static sbyte FromUInt16(T data) => System.Convert.ToSByte(GetUInt16(data));
        static sbyte FromInt32(T data) => System.Convert.ToSByte(GetInt32(data));
        static sbyte FromUInt32(T data) => System.Convert.ToSByte(GetUInt32(data));
        static sbyte FromInt64(T data) => System.Convert.ToSByte(GetInt64(data));
        static sbyte FromUInt64(T data) => System.Convert.ToSByte(GetUInt64(data));

        sbyte ConvertGeneric(T data) => FallbackConverter.Convert<sbyte>(data, "sbyte");

        public sbyte Convert(T data)
        {
            try
            {
                return _converter(data);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                throw new ConversionException($"Could not convert {data} to sbyte", ex);
            }
        }

        public Type To => typeof(sbyte);
    }
}