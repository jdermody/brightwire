using System;

namespace BrightData.Helper.StringTables
{
    /// <summary>
    /// Internal helpers for the string table types
    /// </summary>
    internal static class StringTablesHelper
    {
        /// <summary>
        /// Truncates utf-8 encoded data to at most <paramref name="maxBytes"/> bytes, stepping back over continuation 
        /// bytes so that a multi-byte character is never split by the truncation
        /// </summary>
        /// <param name="utf8">Utf-8 encoded data</param>
        /// <param name="maxBytes">Maximum number of bytes to return</param>
        /// <returns>A span of at most maxBytes bytes, ending on a character boundary</returns>
        public static ReadOnlySpan<byte> TruncateUtf8(this ReadOnlySpan<byte> utf8, int maxBytes)
        {
            if (maxBytes < 0)
                maxBytes = 0;

            var size = Math.Min(maxBytes, utf8.Length);
            // step back over continuation bytes (10xx xxxx) until the cut point is on a character boundary
            while (size > 0 && size < utf8.Length && (utf8[size] & 0xC0) == 0x80)
                --size;

            return utf8[..size];
        }
    }
}
