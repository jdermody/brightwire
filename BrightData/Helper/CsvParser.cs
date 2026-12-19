using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BrightData.Buffer.Composite;

namespace BrightData.Helper
{
    /// <summary>
    /// Simple CSV parser
    /// </summary>
    public class CsvParser
    {
        class ParseState(CsvParser parser)
        {
            List<StringBuilder>? _columnData = null;
            bool _inQuote = false, _isFirstRow = true, _hasRowData = false;
            int _columnIndex = 0;
            public List<ICompositeBuffer<string>>? Columns = null;

            public void Parse(ReadOnlySpan<char> data, uint maxLines, CancellationToken ct)
            {
                var start = 0;
                uint lineCount = 0;
                for (int i = 0, len = data.Length; i < len && !ct.IsCancellationRequested; i++)
                {
                    var ch = data[i];

                    // check for new line
                    if (ch == '\n' && !_inQuote)
                    {
                        FinishLine(data[start..i], false);
                        if (++lineCount == maxLines)
                            return;
                        _hasRowData = false;
                        start = i + 1;
                    }

                    // check for a delimiter, such as a comma
                    else if (ch == parser._delimiter && !_inQuote)
                    {
                        while ((_columnData ??= []).Count <= _columnIndex)
                            _columnData.Add(new StringBuilder());
                        _columnData[_columnIndex++].Append(data[start..i]);
                        start = i + 1;
                        _hasRowData = true;
                    }

                    // check for quote characters
                    else if (ch == parser._quote)
                    {
                        _inQuote = !_inQuote;
                        _hasRowData = true;
                    }
                    else if (ch != '\r')
                        _hasRowData = true;
                }

                // handle case where last line might not have a new line character
                // (also flushes trailing delimiter case where start == data.Length)
                if (_hasRowData)
                    FinishLine(data[start..], true);
            }

            public void ParseLine(ReadOnlySpan<char> line)
            {
                var start = 0;
                for (int i = 0, len = line.Length; i < len; i++)
                {
                    var ch = line[i];

                    // check for new line
                    if (ch == '\n' && !_inQuote)
                    {
                        FinishLine(line[start..i], false);
                        start = i + 1;
                    }

                    // check for a delimiter, such as a comma
                    else if (ch == parser._delimiter && !_inQuote)
                    {
                        while ((_columnData ??= []).Count <= _columnIndex)
                            _columnData.Add(new StringBuilder());
                        _columnData[_columnIndex++].Append(line[start..i]);
                        start = i + 1;
                        _hasRowData = true;
                    }

                    // check for quote characters
                    else if (ch == parser._quote)
                    {
                        _inQuote = !_inQuote;
                        _hasRowData = true;
                    }
                    else if (ch != '\r')
                        _hasRowData = true;
                }
                if (start < line.Length || _hasRowData)
                    FinishLine(line[start..], false);
            }

            public void FinishLine(ReadOnlySpan<char> data, bool force)
            {
                // Initialize _columnData even for single-column CSVs
                while ((_columnData ??= []).Count <= _columnIndex)
                    _columnData.Add(new StringBuilder());

                // add the text to the current string builder (even if empty for empty rows)
                _columnData[_columnIndex].Append(data);
                if (_inQuote)
                    _columnData[_columnIndex].Append('\n');

                if (force || !_inQuote)
                {
                    // flush the string builders to the column buffers
                    for (var j = 0; j <= _columnIndex; j++)
                    {
                        var sb = _columnData[j];
                        var text = sb.ToString();

                        // Strip surrounding quotes
                        if (text.Length >= 2 && text.StartsWith(parser._quote) && text.EndsWith(parser._quote))
                            text = text[1..^1];

                        // Unescape doubled quotes (RFC 4180)
                        var quoteStr = parser._quote.ToString();
                        text = text.Replace(quoteStr + quoteStr, quoteStr);

                        var columns = Columns ??= [];
                        while ((columns ??= []).Count <= j)
                            columns.Add(new StringCompositeBuffer(parser._tempStreams, parser._blockSize, parser._maxBlockSize, parser._maxInMemoryBlocks, parser._maxDistinctItems));

                        // set the column name if needed
                        if (_isFirstRow && parser._firstRowIsHeader)
                            columns[j].MetaData.SetName(text.Trim());
                        else
                            columns[j].Append(text);
                        sb.Clear();
                    }

                    // finish any columns that might have been missed
                    if (Columns?.Count > _columnIndex + 1)
                    {
                        for (var j = _columnIndex + 1; j < Columns.Count; j++)
                        {
                            if (_isFirstRow && parser._firstRowIsHeader)
                                Columns[j].MetaData.SetName(string.Empty);
                            else
                                Columns[j].Append(string.Empty);
                        }
                    }
                    if (_isFirstRow)
                        _isFirstRow = false;
                    _columnIndex = 0;
                    _hasRowData = false;
                }
            }
        }

        readonly bool _firstRowIsHeader;
        readonly char _delimiter, _quote;
        readonly IProvideByteBlocks? _tempStreams;
        readonly int _blockSize, _maxBlockSize;
        readonly uint? _maxInMemoryBlocks, _maxDistinctItems;

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="firstRowIsHeader">True if the first row is a header</param>
        /// <param name="delimiter">Column delimiter character</param>
        /// <param name="quote">Quote character</param>
        /// <param name="tempStreams">Temp stream provider (optional)</param>
        /// <param name="blockSize">Block size in bytes</param>
        /// <param name="maxBlockSize"></param>
        /// <param name="maxInMemoryBlocks">Max number of blocks to keep in memory</param>
        /// <param name="maxDistinctItems">Max number of distinct items to track</param>
        public CsvParser(
            bool firstRowIsHeader,
            char delimiter,
            char quote = '"',
            IProvideByteBlocks? tempStreams = null,
            int blockSize = Consts.DefaultInitialBlockSize,
            int maxBlockSize = Consts.DefaultMaxBlockSize,
            uint? maxInMemoryBlocks = null,
            uint? maxDistinctItems = null
        )
        {
            _firstRowIsHeader  = firstRowIsHeader;
            _delimiter         = delimiter;
            _quote             = quote;
            _tempStreams       = tempStreams;
            _blockSize         = blockSize;
            _maxBlockSize      = maxBlockSize;
            _maxInMemoryBlocks = maxInMemoryBlocks;
            _maxDistinctItems  = maxDistinctItems;
        }

        /// <summary>
        /// Progress notification
        /// </summary>
        public Action<float>? OnProgress { get; set; }

        /// <summary>
        /// Completion notification
        /// </summary>
        public Action? OnComplete { get; set; }

        /// <summary>
        /// Parses CSV from a stream reader
        /// </summary>
        /// <remarks>
        /// Blank/whitespace-only lines are skipped (they do not produce rows). This differs from the
        /// string-based Parse overload, which preserves blank lines as empty rows.
        /// </remarks>
        /// <param name="reader">Stream reader</param>
        /// <param name="maxLines">Max number of lines to read</param>
        /// <param name="ct"></param>
        /// <returns></returns>
        public async Task<List<ICompositeBuffer<string>>?> Parse(StreamReader reader, uint maxLines = uint.MaxValue, CancellationToken ct = default)
        {
            var parseState = new ParseState(this);
            var lineCount = 0;
            while (true)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line == null)
                    break;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                parseState.ParseLine(line);

                // signal progress (only when the underlying stream length is known and seekable)
                var stream = reader.BaseStream;
                if (OnProgress is not null && stream.CanSeek && stream.Length > 0)
                    OnProgress((float)(stream.Position / (double)stream.Length));

                if (++lineCount == maxLines)
                    break;
            }
            // signal complete
            OnComplete?.Invoke();
            return parseState.Columns;
        }

        /// <summary>
        /// Parses CSV from a string
        /// </summary>
        /// <remarks>
        /// Unlike the stream-based Parse overload, blank/whitespace-only lines are preserved as empty rows.
        /// </remarks>
        /// <param name="str">String to parse</param>
        /// <param name="maxLines">Max number of lines to read</param>
        /// <param name="ct"></param>
        /// <returns></returns>
        public List<ICompositeBuffer<string>>? Parse(string str, uint maxLines = uint.MaxValue, CancellationToken ct = default)
        {
            var parseState = new ParseState(this);
            parseState.Parse(str, maxLines, ct);
            return parseState.Columns;
        }
    }
}
