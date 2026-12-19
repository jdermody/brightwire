using System;
using System.ComponentModel;
using System.Globalization;

namespace BrightData.Converter
{
    /// <summary>
    /// Fallback conversion for source types without a direct TypeCode-based conversion
    /// path (for example bool and char sources converting to numeric targets).
    /// </summary>
    /// <typeparam name="T">Source type</typeparam>
    /// <remarks>
    /// Conversion is attempted with <see cref="Convert.ChangeType(object, Type, IFormatProvider)"/>
    /// using the invariant culture — which covers IConvertible sources such as bool
    /// (non-zero becomes 1), char (becomes the code point for integral targets) and
    /// enums — and then with any <see cref="TypeConverter"/> registered on the source
    /// type. Conversions the base class library does not support (for example char to
    /// floating-point or decimal targets) throw a <see cref="ConversionException"/>.
    /// </remarks>
    internal class GenericConverter<T>
        where T : notnull
    {
        /// <summary>
        /// TypeConverter registered for the source type, resolved once per converter instance
        /// </summary>
        readonly TypeConverter _sourceConverter = TypeDescriptor.GetConverter(typeof(T));

        /// <summary>
        /// Converts a value to the target type
        /// </summary>
        /// <typeparam name="TTarget">Target type</typeparam>
        /// <param name="data">Value to convert</param>
        /// <param name="targetName">Friendly name of the target type, used in exception messages</param>
        /// <returns>The converted value</returns>
        /// <exception cref="ConversionException">The value could not be converted to the target type</exception>
        public TTarget Convert<TTarget>(T data, string targetName)
            where TTarget : notnull
        {
            Exception? changeTypeFailure = null;

            if (data is IConvertible)
            {
                try
                {
                    var converted = System.Convert.ChangeType(data, typeof(TTarget), CultureInfo.InvariantCulture);
                    if (converted is TTarget result)
                        return result;
                }
                catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException)
                {
                    // Not convertible via ChangeType — fall through to the TypeConverter path
                    changeTypeFailure = ex;
                }
            }

            if (_sourceConverter.CanConvertTo(typeof(TTarget)))
            {
                object? converted;
                try
                {
                    converted = _sourceConverter.ConvertTo(null, CultureInfo.InvariantCulture, data, typeof(TTarget));
                }
                catch (Exception ex) when (ex is NotSupportedException or InvalidCastException or FormatException or OverflowException)
                {
                    throw new ConversionException($"Could not convert {data} of type {typeof(T)} to {targetName}", ex);
                }
                if (converted is TTarget result)
                    return result;
                throw new ConversionException($"Could not convert {data} of type {typeof(T)} to {targetName}: converter produced {converted?.GetType().Name ?? "null"}", changeTypeFailure);
            }

            throw new ConversionException($"Could not convert {data} of type {typeof(T)} to {targetName}", changeTypeFailure);
        }
    }
}