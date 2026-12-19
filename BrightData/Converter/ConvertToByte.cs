using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace BrightData.Converter
{
    /// <summary>
    /// Converts to byte
    /// </summary>
    /// <typeparam name="T">Source type</typeparam>
    /// <remarks>
    /// Floating-point and decimal sources are rounded using System.Convert rounding:
    /// midpoints round to the nearest even value (2.5 becomes 2, 3.5 becomes 4).
    /// Values outside the byte range — including negative values — throw a
    /// <see cref="ConversionException"/>. String sources are parsed using
    /// <see cref="CultureInfo.InvariantCulture"/>.
    /// </remarks>
    internal class ConvertToByte<T> : ConverterBase<T>, ICanConvert<T, byte>
        where T : notnull
    {
        readonly Func<T, byte> _converter;

        public ConvertToByte()
        {
            var typeCode = Type.GetTypeCode(typeof(T));
            _converter = typeCode switch
            {
                TypeCode.String  => FromString,
                TypeCode.Single  => FromSingle,
                TypeCode.Double  => FromDouble,
                TypeCode.SByte   => FromSByte,
                TypeCode.Byte    => GetByte,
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

        static byte FromString(T str) => byte.Parse(Unsafe.As<T, string>(ref str), CultureInfo.InvariantCulture);
        static byte FromSingle(T data) => System.Convert.ToByte(GetSingle(data));
        static byte FromDouble(T data) => System.Convert.ToByte(GetDouble(data));
        static byte FromSByte(T data) => System.Convert.ToByte(GetSByte(data));
        static byte FromInt16(T data) => System.Convert.ToByte(GetInt16(data));
        static byte FromUInt16(T data) => System.Convert.ToByte(GetUInt16(data));
        static byte FromInt32(T data) => System.Convert.ToByte(GetInt32(data));
        static byte FromUInt32(T data) => System.Convert.ToByte(GetUInt32(data));
        static byte FromInt64(T data) => System.Convert.ToByte(GetInt64(data));
        static byte FromUInt64(T data) => System.Convert.ToByte(GetUInt64(data));
        static byte FromDecimal(T data) => System.Convert.ToByte(GetDecimal(data));

        byte ConvertGeneric(T data) => FallbackConverter.Convert<byte>(data, "byte");

        public byte Convert(T data)
        {
            try
            {
                return _converter(data);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                throw new ConversionException($"Could not convert {data} to byte", ex);
            }
        }

        public Type To => typeof(byte);
    }
}