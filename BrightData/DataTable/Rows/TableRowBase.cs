using System;
using System.Runtime.CompilerServices;

namespace BrightData.DataTable.Rows
{
    /// <summary>
    /// Base class for table rows
    /// </summary>
    /// <param name="Table"></param>
    /// <param name="RowIndex"></param>
    public abstract record TableRowBase(IDataTable Table, uint RowIndex) : IHaveSize, IHaveSingleIndex
    {
        /// <inheritdoc />
        public abstract uint Size { get; }

        uint IHaveSingleIndex.Index => RowIndex;

        /// <summary>
        /// Gets a value from the row
        /// </summary>
        /// <typeparam name="T">Type to retrieve</typeparam>
        /// <param name="columnIndex">Column index</param>
        /// <returns>The value, converted to T if necessary</returns>
        /// <exception cref="InvalidCastException">Thrown if the stored value is null or cannot be converted to T</exception>
        /// <remarks>
        /// Conversion uses <see cref="Convert.ChangeType(object, Type)"/>, which only supports types implementing
        /// <see cref="IConvertible"/> - target types outside that set (e.g. enums or plain structs) must match the
        /// stored type exactly or an <see cref="InvalidCastException"/> is thrown.
        /// </remarks>
        public T Get<T>(uint columnIndex)
        {
            var ret = Get(columnIndex);
            if (ret is null)
                throw new InvalidCastException($"Column {columnIndex} contains a null value but {typeof(T)} was requested");
            if (ret.GetType() != typeof(T))
            {
                if (typeof(T) == typeof(string))
                {
                    var str = ret.ToString() ?? string.Empty;
                    return Unsafe.As<string, T>(ref str);
                }

                // attempt to convert the type
                try
                {
                    return (T)Convert.ChangeType(ret, typeof(T));
                }
                catch (Exception ex)
                {
                    throw new InvalidCastException($"Column {columnIndex} is {ret.GetType()} but requested {typeof(T)} and could not be converted", ex);
                }
            }

            return (T)ret;
        }

        /// <summary>
        /// Gets many values from the row
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="columnIndices"></param>
        /// <returns></returns>
        public T[] GetMany<T>(params uint[] columnIndices)
        {
            var ret = new T[columnIndices.Length];
            var index = 0;
            foreach (var columnIndex in columnIndices)
                ret[index++] = Get<T>(columnIndex);
            return ret;
        }

        /// <summary>
        /// Retrieves a value based on column index
        /// </summary>
        /// <param name="columnIndex"></param>
        /// <returns></returns>
        protected abstract object Get(uint columnIndex);
    }
}
