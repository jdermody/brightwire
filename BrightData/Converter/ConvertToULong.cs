using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace BrightData.Converter
{
    /// <summary>
    /// Converts to unsigned long
    /// </summary>
    /// <typeparam name="T">Source type</typeparam>
    /// <remarks>
    /// Floating-point and decimal sources are rounded using System.Convert rounding:
    /// midpoints round to the nearest even value (2.5 becomes 2, 3.5 becomes 4).
    /// Values outside the ulong range — including negative values — throw a
    /// <see cref="ConversionException"/>. String sources are parsed using
    /// <see cref="CultureInfo.InvariantCulture"/>.
    /// </remarks>
    internal class ConvertToULong<T> : ConverterBase<T>, ICanConvert<T, ulong>
        where T : notnull
    {
        readonly Func<T, ulong> _converter;

        public ConvertToULong()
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
                TypeCode.UInt16  => FromUInt16,
                TypeCode.Int32   => FromInt32,
                TypeCode.UInt32  => FromUInt32,
                TypeCode.Int64   => FromInt64,
                TypeCode.UInt64  => GetUInt64,
                TypeCode.Decimal => FromDecimal,
                _                => ConvertGeneric,
            };
        }

        static ulong FromString(T str) => ulong.Parse(Unsafe.As<T, string>(ref str), CultureInfo.InvariantCulture);
        static ulong FromSingle(T data) => System.Convert.ToUInt64(GetSingle(data));
        static ulong FromDouble(T data) => System.Convert.ToUInt64(GetDouble(data));
        static ulong FromSByte(T data) => System.Convert.ToUInt64(GetSByte(data));
        static ulong FromByte(T data) => GetByte(data);
        static ulong FromInt16(T data) => System.Convert.ToUInt64(GetInt16(data));
        static ulong FromUInt16(T data) => GetUInt16(data);
        static ulong FromInt32(T data) => System.Convert.ToUInt64(GetInt32(data));
        static ulong FromUInt32(T data) => GetUInt32(data);
        static ulong FromInt64(T data) => System.Convert.ToUInt64(GetInt64(data));
        static ulong FromDecimal(T data) => System.Convert.ToUInt64(GetDecimal(data));

        ulong ConvertGeneric(T data) => FallbackConverter.Convert<ulong>(data, "ulong");

        public ulong Convert(T data)
        {
            try
            {
                return _converter(data);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                throw new ConversionException($"Could not convert {data} to ulong", ex);
            }
        }

        public Type To => typeof(ulong);
    }
}