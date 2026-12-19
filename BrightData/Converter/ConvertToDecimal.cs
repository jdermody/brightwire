using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace BrightData.Converter
{
    /// <summary>
    /// Converts to decimal
    /// </summary>
    /// <typeparam name="T">Source type</typeparam>
    /// <remarks>
    /// Values outside the decimal range throw a <see cref="ConversionException"/>.
    /// String sources are parsed using <see cref="CultureInfo.InvariantCulture"/>;
    /// malformed strings throw a <see cref="ConversionException"/>.
    /// </remarks>
    internal class ConvertToDecimal<T> : ConverterBase<T>, ICanConvert<T, decimal>
        where T : notnull
    {
        readonly Func<T, decimal> _converter;

        public ConvertToDecimal()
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
                TypeCode.UInt64  => FromUInt64,
                TypeCode.Decimal => GetDecimal,
                _                => ConvertGeneric,
            };
        }

        static decimal FromString(T str) => decimal.Parse(Unsafe.As<T, string>(ref str), CultureInfo.InvariantCulture);
        static decimal FromSingle(T data) => System.Convert.ToDecimal(GetSingle(data));
        static decimal FromDouble(T data) => System.Convert.ToDecimal(GetDouble(data));
        static decimal FromSByte(T data) => GetSByte(data);
        static decimal FromByte(T data) => GetByte(data);
        static decimal FromInt16(T data) => GetInt16(data);
        static decimal FromUInt16(T data) => GetUInt16(data);
        static decimal FromInt32(T data) => GetInt32(data);
        static decimal FromUInt32(T data) => GetUInt32(data);
        static decimal FromInt64(T data) => GetInt64(data);
        static decimal FromUInt64(T data) => GetUInt64(data);

        decimal ConvertGeneric(T data) => FallbackConverter.Convert<decimal>(data, "decimal");

        public decimal Convert(T data)
        {
            try
            {
                return _converter(data);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                throw new ConversionException($"Could not convert {data} to decimal", ex);
            }
        }

        public Type To => typeof(decimal);
    }
}