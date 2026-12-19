using System;

namespace BrightData.Converter
{
    /// <summary>
    /// Thrown when a value cannot be converted to the target type — for example when
    /// a string is not in a valid format, a numeric value is out of range for the
    /// target type, or no conversion path exists between the source and target types.
    /// Factory level problems (unsupported type pairs) throw
    /// <see cref="NotImplementedException"/> when the converter is created instead.
    /// </summary>
    public class ConversionException : Exception
    {
        /// <summary>
        /// Creates a new ConversionException
        /// </summary>
        /// <param name="message">Description of the conversion failure</param>
        public ConversionException(string message) : base(message) { }

        /// <summary>
        /// Creates a new ConversionException wrapping the underlying failure
        /// </summary>
        /// <param name="message">Description of the conversion failure</param>
        /// <param name="innerException">The conversion failure being wrapped</param>
        public ConversionException(string message, Exception? innerException) : base(message, innerException) { }
    }
}