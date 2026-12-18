using System.Collections.Frozen;
using BrightData.Types;
using Parquet;
using Parquet.Data;
using Parquet.Schema;

namespace BrightData.Parquet
{
    public static class ExtensionMethods
    {
        /// <summary>
        /// Readers for the Parquet column types BrightData supports, keyed by normalised CLR type.
        /// Nullable columns are handled by <see cref="ReadColumnAsync{T}"/>, which substitutes the
        /// default for the column type where a source value was null. Binary (BYTE_ARRAY) columns
        /// are read via <see cref="ReadBinaryColumnAsync"/>, which coerces nulls to empty blobs.
        /// </summary>
        static readonly FrozenDictionary<Type, Func<ParquetRowGroupReader, DataField, Array, CancellationToken, Task>> _readers =
            new Dictionary<Type, Func<ParquetRowGroupReader, DataField, Array, CancellationToken, Task>>
            {
                { typeof(string),   (r, f, d, ct) => r.ReadAsync(f, (string[])d, null, ct).AsTask() },
                { typeof(BinaryData), (r, f, d, ct) => ReadBinaryColumnAsync(r, f, (BinaryData[])d, ct) },
                { typeof(bool),     (r, f, d, ct) => ReadColumnAsync(r, f, (bool[])d, ct) },
                { typeof(sbyte),    (r, f, d, ct) => ReadColumnAsync(r, f, (sbyte[])d, ct) },
                { typeof(short),    (r, f, d, ct) => ReadColumnAsync(r, f, (short[])d, ct) },
                { typeof(int),      (r, f, d, ct) => ReadColumnAsync(r, f, (int[])d, ct) },
                { typeof(long),     (r, f, d, ct) => ReadColumnAsync(r, f, (long[])d, ct) },
                { typeof(float),    (r, f, d, ct) => ReadColumnAsync(r, f, (float[])d, ct) },
                { typeof(double),   (r, f, d, ct) => ReadColumnAsync(r, f, (double[])d, ct) },
                { typeof(decimal),  (r, f, d, ct) => ReadColumnAsync(r, f, (decimal[])d, ct) },
                { typeof(DateTime), (r, f, d, ct) => ReadColumnAsync(r, f, (DateTime[])d, ct) },
                { typeof(byte),     (r, f, d, ct) => ReadColumnAsync(r, f, (byte[])d, ct) },
                { typeof(ushort),   (r, f, d, ct) => ReadColumnAsync(r, f, (ushort[])d, ct) },
                { typeof(uint),     (r, f, d, ct) => ReadColumnAsync(r, f, (uint[])d, ct) },
                { typeof(ulong),    (r, f, d, ct) => ReadColumnAsync(r, f, (ulong[])d, ct) },
            }.ToFrozenDictionary();

        /// <summary>
        /// Writers for the BrightData column types that map to Parquet, keyed by column type
        /// </summary>
        static readonly FrozenDictionary<BrightDataType, Func<ParquetRowGroupWriter, DataField, Array, CancellationToken, Task>> _writers =
            new Dictionary<BrightDataType, Func<ParquetRowGroupWriter, DataField, Array, CancellationToken, Task>>
            {
                { BrightDataType.String,  (w, f, d, _) => w.WriteAsync(f, (string[])d) },
                { BrightDataType.Boolean, (w, f, d, ct) => w.WriteAsync<bool>(f, (bool[])d, null, null, ct) },
                { BrightDataType.SByte,   (w, f, d, ct) => w.WriteAsync<sbyte>(f, (sbyte[])d, null, null, ct) },
                { BrightDataType.Byte,    (w, f, d, ct) => w.WriteAsync<byte>(f, (byte[])d, null, null, ct) },
                { BrightDataType.Short,   (w, f, d, ct) => w.WriteAsync<short>(f, (short[])d, null, null, ct) },
                { BrightDataType.UShort,  (w, f, d, ct) => w.WriteAsync<ushort>(f, (ushort[])d, null, null, ct) },
                { BrightDataType.Int,     (w, f, d, ct) => w.WriteAsync<int>(f, (int[])d, null, null, ct) },
                { BrightDataType.UInt,    (w, f, d, ct) => w.WriteAsync<uint>(f, (uint[])d, null, null, ct) },
                { BrightDataType.Float,   (w, f, d, ct) => w.WriteAsync<float>(f, (float[])d, null, null, ct) },
                { BrightDataType.Long,    (w, f, d, ct) => w.WriteAsync<long>(f, (long[])d, null, null, ct) },
                { BrightDataType.ULong,   (w, f, d, ct) => w.WriteAsync<ulong>(f, (ulong[])d, null, null, ct) },
                { BrightDataType.Double,  (w, f, d, ct) => w.WriteAsync<double>(f, (double[])d, null, null, ct) },
                { BrightDataType.Decimal, (w, f, d, ct) => w.WriteAsync<decimal>(f, (decimal[])d, null, null, ct) },
                { BrightDataType.Date,    (w, f, d, ct) => w.WriteAsync<DateTime>(f, (DateTime[])d, null, null, ct) },
                { BrightDataType.BinaryData, (w, f, d, _) => WriteBinaryColumnAsync(w, f, (BinaryData[])d) },
            }.ToFrozenDictionary();

        /// <summary>
        /// Normalises the CLR type reported by the Parquet reader. Parquet.Net maps a
        /// <c>BYTE_ARRAY</c> + <c>UTF8</c> string column to <see cref="ReadOnlyMemory{char}"/>,
        /// and a plain <c>BYTE_ARRAY</c> (binary) column to <see cref="ReadOnlyMemory{byte}"/>,
        /// neither of which is a recognised BrightData column type - they map to
        /// <see cref="string"/> and <see cref="BinaryData"/> respectively.
        /// </summary>
        static Type GetClrType(DataField field)
        {
            var clrType = field.ClrType;
            if (clrType == typeof(ReadOnlyMemory<char>))
                return typeof(string);
            if (clrType == typeof(ReadOnlyMemory<byte>))
                return typeof(BinaryData);
            return clrType;
        }

        /// <summary>
        /// Validates and normalises the CLR types of all columns up front, so an unsupported
        /// column fails fast with a message naming the offending column, rather than part way
        /// through reading the first row group
        /// </summary>
        static Type[] GetColumnTypes(DataField[] fields)
        {
            var columnTypes = new Type[fields.Length];
            for (var i = 0; i < fields.Length; i++) {
                var field = fields[i];
                var columnType = GetClrType(field);
                if (!_readers.ContainsKey(columnType))
                    throw new NotSupportedException($"Column '{field.Name}' has unsupported Parquet type '{field.ClrType}'.");
                columnTypes[i] = columnType;
            }
            return columnTypes;
        }

        /// <summary>
        /// Reads a column of <typeparamref name="T"/> values into <paramref name="target"/>.
        /// <para>
        /// BrightData columns are non-nullable, so for nullable Parquet columns, null values are
        /// substituted with the default of the column type. Nullable columns must be read via
        /// Parquet.Net's definition-level aware overload - reading them with the non-nullable
        /// overload throws, even when the column happens to contain no nulls.
        /// </para>
        /// </summary>
        static async Task ReadColumnAsync<T>(ParquetRowGroupReader reader, DataField field, T[] target, CancellationToken ct)
            where T : struct
        {
            if (!field.IsNullable) {
                await reader.ReadAsync<T>(field, target, null, ct).ConfigureAwait(false);
                return;
            }

            var values = new T?[target.Length];
            await reader.ReadAsync<T>(field, values, null, ct).ConfigureAwait(false);
            for (var i = 0; i < target.Length; i++)
                target[i] = values[i] ?? default;
        }

        /// <summary>
        /// Reads a column of binary (BYTE_ARRAY) values into <paramref name="target"/>. Parquet.Net
        /// exposes binary columns through its byte-array read overload, which - like the string
        /// overload - fills null entries for nullable columns; those are coerced to the empty blob,
        /// consistent with the null handling for the other column types.
        /// </summary>
        static async Task ReadBinaryColumnAsync(ParquetRowGroupReader reader, DataField field, BinaryData[] target, CancellationToken ct)
        {
            var values = new byte[target.Length][];
            await reader.ReadAsync(field, values, null, ct).ConfigureAwait(false);
            for (var i = 0; i < target.Length; i++)
                target[i] = values[i] is null ? BinaryData.Empty : new BinaryData(values[i]);
        }

        /// <summary>
        /// Writes a column of binary values via Parquet.Net's byte-array write helper. Unlike the
        /// generic write overloads, the helper has no cancellation token parameter.
        /// </summary>
        static Task WriteBinaryColumnAsync(ParquetRowGroupWriter writer, DataField field, BinaryData[] data)
        {
            var values = new byte[data.Length][];
            for (var i = 0; i < data.Length; i++)
                values[i] = data[i].Data.ToArray();
            return writer.WriteAsync(field, values);
        }

        /// <summary>
        /// Maps a BrightData column type to the CLR type Parquet.Net uses to represent it in the
        /// schema. BinaryData columns are Parquet BYTE_ARRAY (binary) columns, which Parquet.Net
        /// models as byte[] - BrightDataType.BinaryData.GetDataType() returns the BrightData
        /// BinaryData struct, which Parquet.Net does not recognise.
        /// </summary>
        static Type GetParquetClrType(BrightDataType columnType) =>
            columnType == BrightDataType.BinaryData ? typeof(byte[]) : columnType.GetDataType();

        /// <summary>
        /// Appends a column of freshly read values to its buffer. Null strings become the empty
        /// string, as BrightData string columns are non-nullable.
        /// </summary>
        static void AppendColumn(ICompositeBuffer buffer, Type columnType, Array data)
        {
            if (columnType == typeof(string)) {
                var strings = (string[])data;
                var stringBuffer = (ICompositeBuffer<string>)buffer;
                for (var i = 0; i < strings.Length; i++)
                    stringBuffer.Append(strings[i] ?? string.Empty);
            }
            else {
                for (var i = 0; i < data.Length; i++)
                    buffer.AppendObject(data.GetValue(i)!);
            }
        }

        /// <summary>
        /// Loads a Parquet file as a BrightData data table. Nullable columns are coerced - null
        /// values become the default for the column type, null strings become the empty
        /// string, and null binary blobs become the empty blob. Binary (BYTE_ARRAY) columns
        /// become BinaryData columns. The input stream is left open - the Parquet reader is disposed with
        /// <c>leaveStreamOpen: true</c>. If <paramref name="outputStream"/> is given, the
        /// materialised table is also written to it; it need not be seekable.
        /// </summary>
        public static async Task<IDataTable> LoadParquetDataTableFromStream(
            this BrightDataContext context,
            Stream inputStream,
            Stream? outputStream = null,
            CancellationToken ct = default)
        {
            await using var reader = await ParquetReader.CreateAsync(inputStream, leaveStreamOpen: true, cancellationToken: ct);
            var fields = reader.Schema.DataFields;
            var columnCount = fields.Length;
            var columnTypes = GetColumnTypes(fields);

            var builder = context.CreateTableBuilder();
            var columnMetaData = new MetaData[columnCount];
            for (var i = 0; i < columnCount; i++)
                columnMetaData[i] = new MetaData().SetName(fields[i].Name);

            // Read metadata
            foreach (var (key, value) in reader.CustomMetadata)
                builder.TableMetaData.Set(key, value);

            var columns = new ICompositeBuffer?[columnCount];

            // Read data from each row group
            for (var i = 0; i < reader.RowGroupCount; i++)
            {
                using var rowGroupReader = reader.OpenRowGroupReader(i);
                var rowCount = (int)rowGroupReader.RowCount;
                for (var j = 0; j < columnCount; j++)
                {
                    var columnType = columnTypes[j];
                    var buffer = columns[j] ??= builder.CreateColumn(columnType.GetBrightDataType(), columnMetaData[j]);
                    var data = Array.CreateInstance(columnType, rowCount);
                    await _readers[columnType](rowGroupReader, fields[j], data, ct).ConfigureAwait(false);
                    AppendColumn(buffer, columnType, data);
                }
            }

            var memStream = new MemoryStream();
            await builder.WriteTo(memStream);
            memStream.Position = 0;

            if (outputStream != null) {
                memStream.Position = 0;
                await memStream.CopyToAsync(outputStream, ct);
            }

            memStream.Position = 0;
            return await context.LoadTableFromStream(memStream);
        }

        /// <summary>
        /// Loads a Parquet file as a BrightData data table. Alias of
        /// <see cref="LoadParquetDataTableFromStream"/>.
        /// </summary>
        public static Task<IDataTable> CreateTableFromParquet(
            this BrightDataContext context,
            Stream inputStream,
            Stream? outputStream,
            CancellationToken ct = default)
        {
            return LoadParquetDataTableFromStream(context, inputStream, outputStream, ct);
        }

        /// <summary>
        /// Writes the data table as a Parquet file - each block of each column becomes one row
        /// group. Column types that have no Parquet mapping (e.g. vectors, index lists) throw
        /// <see cref="NotSupportedException"/>, and a table with no columns throws
        /// <see cref="InvalidOperationException"/>.
        /// </summary>
        public static async Task WriteAsParquet(this IDataTable dataTable, Stream output, CancellationToken ct = default)
        {
            var columnTypes = dataTable.ColumnTypes;
            if (columnTypes.Length == 0)
                throw new InvalidOperationException("Cannot write a Parquet file: the data table has no columns.");

            foreach (var columnType in columnTypes) {
                if (!_writers.ContainsKey(columnType))
                    throw new NotSupportedException($"Column type '{columnType}' is not supported for Parquet writing.");
            }

            var dataFields = dataTable.ColumnMetaData
                .Zip(columnTypes)
                .Select((x, i) => new DataField(
                    x.First.GetName($"Column {i + 1}"),
                    GetParquetClrType(x.Second),
                    false,
                    false))
                .ToArray();
            var schema = new ParquetSchema(dataFields.Cast<Field>().ToArray());

            // Create a parquet writer
            await using var writer = await ParquetWriter.CreateAsync(schema, output);

            // Write the metadata
            writer.CustomMetadata = dataTable.MetaData.AllKeys
                .ToDictionary(k => k, k => dataTable.MetaData.Get(k)?.ToString() ?? string.Empty);

            var columns = dataTable.GetColumns();
            var blockCount = columns[0].BlockSizes.Length;

            // Write each block
            for (uint i = 0; i < blockCount; i++)
            {
                using var rowGroupWriter = writer.CreateRowGroup();
                var columnIndex = 0;
                foreach (var column in columns)
                {
                    var block = await column.GetBlock(i);
                    var field = dataFields[columnIndex];
                    var colType = column.MetaData.GetColumnType();

                    if (!_writers.TryGetValue(colType, out var writeAsync))
                        throw new NotSupportedException($"Unsupported Parquet write type: {colType}");

                    await writeAsync(rowGroupWriter, field, block, ct);
                    ++columnIndex;
                }
            }
        }

        /// <summary>
        /// Loads a Parquet file from disk as a BrightData data table
        /// </summary>
        public static async Task<IDataTable> LoadParquetDataTableFromFile(this BrightDataContext context, string path)
        {
            await using var stream = File.OpenRead(path);
            return await LoadParquetDataTableFromStream(context, stream);
        }
    }
}