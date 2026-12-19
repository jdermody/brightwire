using System;

namespace BrightData.Converter
{
    /// <summary>
    /// Converts to string, matching the behaviour of the buffer level ToStringConverter
    /// </summary>
    /// <typeparam name="T">Source type</typeparam>
    internal class ConvertToString<T> : ConverterBase<T>, ICanConvert<T, string>
        where T : notnull
    {
        public string Convert(T data) => data.ToString() ?? string.Empty;
        public Type To => typeof(string);
    }
}