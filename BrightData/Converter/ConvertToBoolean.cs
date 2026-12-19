using System;
using System.Numerics;

namespace BrightData.Converter
{
    /// <summary>
    /// Converts to boolean: zero becomes false, any other value — including negative
    /// values and NaN — becomes true
    /// </summary>
    /// <typeparam name="T">
    /// Source type. Unlike the other converters in this folder — which accept any
    /// notnull source type and dispatch on Type.GetTypeCode — this converter is
    /// numeric-only by design: comparing against zero requires INumber&lt;T&gt;. The
    /// factory only routes numeric source types to it.
    /// </typeparam>
    internal class ConvertToBoolean<T> : ConverterBase<T>, ICanConvert<T, bool>
        where T : INumber<T>
    {
        public bool Convert(T data)
        {
            return data != T.Zero;
        }

        public Type To => typeof(bool);
    }
}