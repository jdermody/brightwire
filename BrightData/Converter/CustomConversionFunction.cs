using System;

namespace BrightData.Converter
{
    /// <summary>
    /// Adapts a user supplied conversion function to the converter interfaces.
    /// Exceptions thrown by the function propagate unchanged.
    /// </summary>
    /// <typeparam name="FT">Source type</typeparam>
    /// <typeparam name="TT">Target type</typeparam>
    /// <param name="converter">The conversion function to adapt</param>
    internal class CustomConversionFunction<FT, TT>(Func<FT, TT> converter) : ConverterBase<FT>, ICanConvert<FT, TT>
        where FT : notnull
        where TT : notnull
    {
        public TT Convert(FT data) => converter(data);
        public Type To => typeof(TT);
    }
}