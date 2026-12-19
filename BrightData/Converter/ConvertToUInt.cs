using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace BrightData.Converter
{
    /// <summary>
    /// Converts to unsigned int
    /// </summary>
    /// <typeparam name="T">Source type</typeparam>
    /// <remarks>
    /// Floating-point and decimal sources are rounded using System.Convert rounding:
    /// midpoints round to the nearest even value (2.5 becomes 2, 3.5 becomes 4).
    /// Values outside the uint range — including negative values — throw a
    /// <see cref="ConversionException"/>. String sources are parsed using
    /// <see cref="CultureInfo.InvariantCulture"/>.
    /// </remarks>
    internal class ConvertToUInt<T> : ConverterBase<T>, ICanConvert<T, uint>
        where T : notnull
    {
        readonly Func<T, uint> _converter;

        public ConvertToUInt()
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
                TypeCode.UInt32  => GetUInt32,
                TypeCode.Int64   => FromInt64,
                TypeCode.UInt64  => FromUInt64,
                TypeCode.Decimal => FromDecimal,
                _                => ConvertGeneric,
            };
        }

        static uint FromString(T str) => uint.Parse(Unsafe.As<T, string>(ref str), CultureInfo.InvariantCulture);
        static uint FromSingle(T data) => System.Convert.ToUInt32(GetSingle(data));
        static uint FromDouble(T data) => System.Convert.ToUInt32(GetDouble(data));
        static uint FromSByte(T data) => System.Convert.ToUInt32(GetSByte(data));
        static uint FromByte(T data) => GetByte(data);
        static uint FromInt16(T data) => System.Convert.ToUInt32(GetInt16(data));
        static uint FromUInt16(T data) => GetUInt16(data);
        static uint FromInt32(T data) => System.Convert.ToUInt32(GetInt32(data));
        static uint FromInt64(T data) => System.Convert.ToUInt32(GetInt64(data));
        static uint FromUInt64(T data) => System.Convert.ToUInt32(GetUInt64(data));
        static uint FromDecimal(T data) => System.Convert.ToUInt32(GetDecimal(data));

        uint ConvertGeneric(T data) => FallbackConverter.Convert<uint>(data, "uint");

        public uint Convert(T data)
        {
            try
            {
                return _converter(data);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                throw new ConversionException($"Could not convert {data} to uint", ex);
            }
        }

        public Type To => typeof(uint);
    }
}