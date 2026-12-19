using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace BrightData.Converter
{
    /// <summary>
    /// Converts to unsigned short
    /// </summary>
    /// <typeparam name="T">Source type</typeparam>
    /// <remarks>
    /// Floating-point and decimal sources are rounded using System.Convert rounding:
    /// midpoints round to the nearest even value (2.5 becomes 2, 3.5 becomes 4).
    /// Values outside the ushort range — including negative values — throw a
    /// <see cref="ConversionException"/>. String sources are parsed using
    /// <see cref="CultureInfo.InvariantCulture"/>.
    /// </remarks>
    internal class ConvertToUShort<T> : ConverterBase<T>, ICanConvert<T, ushort>
        where T : notnull
    {
        readonly Func<T, ushort> _converter;

        public ConvertToUShort()
        {
            var typeCode = Type.GetTypeCode(typeof(T));
            _converter = typeCode switch
            {
                TypeCode.String  => FromString,
                TypeCode.Single  => FromSingle,
                TypeCode.Double  => FromDouble,
                TypeCode.SByte   => FromSByte,
                TypeCode.Byte    => FromByte,
                TypeCode.Int16   => FromInt16,
                TypeCode.UInt16  => GetUInt16,
                TypeCode.Int32   => FromInt32,
                TypeCode.UInt32  => FromUInt32,
                TypeCode.Int64   => FromInt64,
                TypeCode.UInt64  => FromUInt64,
                TypeCode.Decimal => FromDecimal,
                _                => ConvertGeneric,
            };
        }

        static ushort FromString(T str) => ushort.Parse(Unsafe.As<T, string>(ref str), CultureInfo.InvariantCulture);
        static ushort FromSingle(T data) => System.Convert.ToUInt16(GetSingle(data));
        static ushort FromDouble(T data) => System.Convert.ToUInt16(GetDouble(data));
        static ushort FromSByte(T data) => System.Convert.ToUInt16(GetSByte(data));
        static ushort FromByte(T data) => GetByte(data);
        static ushort FromInt16(T data) => System.Convert.ToUInt16(GetInt16(data));
        static ushort FromInt32(T data) => System.Convert.ToUInt16(GetInt32(data));
        static ushort FromUInt32(T data) => System.Convert.ToUInt16(GetUInt32(data));
        static ushort FromInt64(T data) => System.Convert.ToUInt16(GetInt64(data));
        static ushort FromUInt64(T data) => System.Convert.ToUInt16(GetUInt64(data));
        static ushort FromDecimal(T data) => System.Convert.ToUInt16(GetDecimal(data));

        ushort ConvertGeneric(T data) => FallbackConverter.Convert<ushort>(data, "ushort");

        public ushort Convert(T data)
        {
            try
            {
                return _converter(data);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                throw new ConversionException($"Could not convert {data} to ushort", ex);
            }
        }

        public Type To => typeof(ushort);
    }
}