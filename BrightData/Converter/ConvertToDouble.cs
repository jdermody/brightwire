using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace BrightData.Converter
{
    /// <summary>
    /// Converts to double
    /// </summary>
    /// <typeparam name="T">Source type</typeparam>
    /// <remarks>
    /// String sources are parsed using <see cref="CultureInfo.InvariantCulture"/>;
    /// malformed strings throw a <see cref="ConversionException"/>.
    /// </remarks>
    internal class ConvertToDouble<T> : ConverterBase<T>, ICanConvert<T, double>
        where T : notnull
    {
        readonly Func<T, double> _converter;

        public ConvertToDouble()
        {
            var typeCode = Type.GetTypeCode(typeof(T));
            _converter = typeCode switch
            {
                TypeCode.String  => FromString,
                TypeCode.Single  => FromSingle,
                TypeCode.Double  => GetDouble,
                TypeCode.SByte   => FromSByte,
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

        static double FromString(T str) => double.Parse(Unsafe.As<T, string>(ref str), CultureInfo.InvariantCulture);
        static double FromSingle(T data) => System.Convert.ToDouble(GetSingle(data));
        static double FromDecimal(T data) => System.Convert.ToDouble(GetDecimal(data));
        static double FromSByte(T data) => GetSByte(data);
        static double FromByte(T data) => GetByte(data);
        static double FromInt16(T data) => GetInt16(data);
        static double FromUInt16(T data) => GetUInt16(data);
        static double FromInt32(T data) => GetInt32(data);
        static double FromUInt32(T data) => GetUInt32(data);
        static double FromInt64(T data) => GetInt64(data);
        static double FromUInt64(T data) => GetUInt64(data);

        double ConvertGeneric(T data) => FallbackConverter.Convert<double>(data, "double");

        public double Convert(T data)
        {
            try
            {
                return _converter(data);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                throw new ConversionException($"Could not convert {data} to double", ex);
            }
        }

        public Type To => typeof(double);
    }
}