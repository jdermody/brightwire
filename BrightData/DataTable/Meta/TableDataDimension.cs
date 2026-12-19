using System;
using BrightData.Types;

namespace BrightData.DataTable.Meta
{
    /// <summary>
    /// A data dimension from a table
    /// </summary>
    /// <param name="dataType"></param>
    /// <param name="buffer"></param>
    public class TableDataDimension(BrightDataType dataType, IReadOnlyBuffer buffer) : IDataDimension
    {
        /// <inheritdoc />
        public BrightDataType DataType => dataType;

        /// <inheritdoc />
        public IReadOnlyBuffer<T> GetBuffer<T>() where T : notnull => buffer.ConvertToBuffer<T>();

        /// <inheritdoc />
        public IDataTypeSpecification? Specification => null;

        /// <inheritdoc />
        public uint Size => buffer.Size;
    }
}
