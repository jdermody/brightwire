using System;

namespace BrightData.Converter
{
    /// <summary>
    /// Converter that does not actually convert
    /// </summary>
    /// <typeparam name="T">Type converted to and from</typeparam>
    internal class NopConverter<T> : ConverterBase<T>, ICanConvert<T, T> where T : notnull
    {
        public T Convert(T data) => data;
        public Type To => typeof(T);
    }
}