using Microsoft.Data.Analysis;

namespace BrightData.DataFrame
{
    public static class ExtensionMethods
    {
        /// <summary>
        /// Converts the data table to a Microsoft.Data.Analysis DataFrame
        /// </summary>
        /// <remarks>
        /// Each column is materialised eagerly: the DataFrameColumn constructors consume the column
        /// buffers through blocking enumeration, so the full table is held in memory twice (source
        /// buffers plus DataFrame columns) for the duration of the conversion. Column types without
        /// a DataFrame mapping (e.g. vectors, index lists, binary data) throw
        /// <see cref="NotSupportedException"/>.
        /// </remarks>
        /// <param name="dataTable">Table to convert</param>
        /// <returns>A DataFrame with one column per data table column</returns>
        public static Microsoft.Data.Analysis.DataFrame ToDataFrame(this IDataTable dataTable)
        {
            return new Microsoft.Data.Analysis.DataFrame(
                dataTable.ColumnTypes.Zip(dataTable.ColumnMetaData).Select((x, i) => {
                    var (dataType, metaData) = x;
                    var defaultName = $"Column {i + 1}";

                    return (DataFrameColumn)(dataType switch {
                        BrightDataType.Boolean => new BooleanDataFrameColumn(metaData.GetName(defaultName), dataTable.GetColumn<bool>((uint)i).Enumerate()),
                        BrightDataType.Byte    => new ByteDataFrameColumn(metaData.GetName(defaultName), dataTable.GetColumn<byte>((uint)i).Enumerate()),
                        BrightDataType.Date    => new DateTimeDataFrameColumn(metaData.GetName(defaultName), dataTable.GetColumn<DateTime>((uint)i).Enumerate()),
                        BrightDataType.Double  => new DoubleDataFrameColumn(metaData.GetName(defaultName), dataTable.GetColumn<double>((uint)i).Enumerate()),
                        BrightDataType.Decimal => new DecimalDataFrameColumn(metaData.GetName(defaultName), dataTable.GetColumn<decimal>((uint)i).Enumerate()),
                        BrightDataType.Float   => new SingleDataFrameColumn(metaData.GetName(defaultName), dataTable.GetColumn<float>((uint)i).Enumerate()),
                        BrightDataType.Int     => new Int32DataFrameColumn(metaData.GetName(defaultName), dataTable.GetColumn<int>((uint)i).Enumerate()),
                        BrightDataType.Long    => new Int64DataFrameColumn(metaData.GetName(defaultName), dataTable.GetColumn<long>((uint)i).Enumerate()),
                        BrightDataType.SByte   => new SByteDataFrameColumn(metaData.GetName(defaultName), dataTable.GetColumn<sbyte>((uint)i).Enumerate()),
                        BrightDataType.Short   => new Int16DataFrameColumn(metaData.GetName(defaultName), dataTable.GetColumn<short>((uint)i).Enumerate()),
                        BrightDataType.String  => new StringDataFrameColumn(metaData.GetName(defaultName), dataTable.GetColumn<string>((uint)i).Enumerate()),
                        BrightDataType.UInt    => new UInt32DataFrameColumn(metaData.GetName(defaultName), dataTable.GetColumn<uint>((uint)i).Enumerate()),
                        BrightDataType.ULong   => new UInt64DataFrameColumn(metaData.GetName(defaultName), dataTable.GetColumn<ulong>((uint)i).Enumerate()),
                        BrightDataType.UShort  => new UInt16DataFrameColumn(metaData.GetName(defaultName), dataTable.GetColumn<ushort>((uint)i).Enumerate()),
                        _                      => throw new NotSupportedException($"{dataType} cannot be converted to data frame column")
                    });
                })
            );
        }

        /// <summary>
        /// Creates a data table builder with one column per DataFrame column, ready for rows to be added
        /// </summary>
        /// <remarks>
        /// The builder is returned unbuilt; call Build or BuildInMemory to materialise the table. Rows
        /// are copied from the frame's row accessor one at a time.
        /// </remarks>
        /// <param name="dataFrame">Source frame</param>
        /// <param name="context">Bright data context used to create the builder</param>
        /// <returns>An unbuilt table builder mirroring the DataFrame's columns</returns>
        public static IBuildDataTables ToDataTableBuilder(this Microsoft.Data.Analysis.DataFrame dataFrame, BrightDataContext context)
        {
            var builder = context.CreateTableBuilder();
            foreach (var column in dataFrame.Columns)
                builder.CreateColumn(column.DataType.GetBrightDataType(), column.Name);

            var numColumns = dataFrame.Columns.Count;
            var buffer = new object[numColumns];
            foreach (var row in dataFrame.Rows) {
                for(var i = 0; i < numColumns; i++)
                    buffer[i] = row[i];
                builder.AddRow(buffer);
            }

            return builder;
        }
    }
}
