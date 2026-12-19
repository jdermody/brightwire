using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BrightData.Buffer.Composite;
using BrightData.Buffer.ReadOnly;
using BrightData.Buffer.ReadOnly.Helper;
using BrightData.Converter;
using BrightData.DataTable.Columns;
using BrightData.DataTable.Meta;
using BrightData.DataTable.Rows;
using BrightData.Helper;
using BrightData.LinearAlgebra.ReadOnly;
using BrightData.Types;
using CommunityToolkit.HighPerformance;

namespace BrightData.DataTable
{
    /// <summary>
    /// Column oriented data table
    /// </summary>
    internal class ColumnOrientedDataTable : IDataTable, ITensorDataProvider
    {
        // Block size (in items) used when reading column data - matches the codebase-wide default
        const int ReaderBlockSize = Consts.DefaultInitialBlockSize;
        internal readonly struct Column
        {
            public BrightDataType DataType { get; init; }
            public uint DataTypeSize { get; init; }
            public override string ToString() => $"{DataType} ({DataTypeSize})";
        }
        protected readonly IByteBlockReader                      _reader;
        protected readonly TableHeader                           _header;
        protected readonly Column[]                              _columns;
        protected readonly IReadOnlyBufferWithMetaData[]         _columnReader;
        protected readonly MetaData[]                            _columnMetaData;
        BlockMapper<DataRangeColumnType, ReadOnlyVector<float>>  _vectorMapper;
        BlockMapper<MatrixColumnType, ReadOnlyMatrix<float>>     _matrixMapper;
        BlockMapper<Tensor3DColumnType, ReadOnlyTensor3D<float>> _tensor3DMapper;
        BlockMapper<Tensor4DColumnType, ReadOnlyTensor4D<float>> _tensor4DMapper;
        List<string>?                                            _strings;
        ReadOnlyMemory<byte>?                                    _binaryData;
        ReadOnlyMemory<float>?                                   _tensors;
        ReadOnlyMemory<uint>?                                    _indices;
        ReadOnlyMemory<WeightedIndexList.Item>?                  _weightedIndices;
        // Size in bytes of the meta data region as loaded - used to zero-pad subsequent
        // PersistMetaData writes so stale bytes can never be re-parsed
        uint                                                      _metaDataSize;
        // Cache of converted columns keyed by (column index, requested type), guarded by
        // _columnLock so a SetTensorMappers rebuild cannot race with a GetColumn<T> that
        // would otherwise cache a wrapper over a reader that has already been replaced.
        readonly Lock                                                                _columnLock = new();
        readonly Dictionary<(uint Index, Type DataType), IReadOnlyBufferWithMetaData>  _columnCache = new();

        ColumnOrientedDataTable(BrightDataContext context, TableHeader header, Column[] columns, ReadOnlyMemory<byte> metaData, IByteBlockReader reader)
        {
            Context = context;
            _reader = reader;
            _header = header;
            _columns = columns;
            _metaDataSize = (uint)metaData.Length;
            if (_header.Orientation != DataTableOrientation.ColumnOriented)
                throw new ArgumentException("Expected to read a column oriented table", nameof(header));
            if (_header.ColumnCount == 0)
                throw new ArgumentException("Expected data table to contain at least one column", nameof(header));
            if (_header.RowCount == 0)
                throw new ArgumentException("Expected data table to contain at least one row", nameof(header));

            // default tensor creators
            _vectorMapper   = GetVectors;
            _matrixMapper   = GetMatrices;
            _tensor3DMapper = Get3DTensors;
            _tensor4DMapper = Get4DTensors;

            // get column types
            ColumnTypes = new BrightDataType[ColumnCount];
            for(var i = 0; i < ColumnCount; i++)
                ColumnTypes[i] = _columns[i].DataType;

            // read the metadata - the first record is the table metadata,
            // followed by one record per column
            _columnMetaData = new MetaData[ColumnCount];
            var metadataReader = new BinaryReader(metaData.AsStream(), Encoding.UTF8, true);
            MetaData = new(metadataReader);
            for (var i = 1; i < ColumnCount + 1; i++)
                _columnMetaData[i-1] = new(metadataReader);

            // create column readers
            _columnReader       = new IReadOnlyBufferWithMetaData[ColumnCount];
            CreateColumnReaders();
        }

        /// <summary>
        /// Loads a data table, validating the header and all declared regions against the source size
        /// </summary>
        /// <param name="context"></param>
        /// <param name="reader"></param>
        /// <returns></returns>
        /// <exception cref="InvalidDataException">Thrown if the source does not contain a well formed data table</exception>
        public static async Task<IDataTable> Load(BrightDataContext context, IByteBlockReader reader)
        {
            var columnRecordSize = Unsafe.SizeOf<Column>();
            try {
                var headerSize = Unsafe.SizeOf<TableHeader>();
                if (reader.Size < headerSize)
                    throw new InvalidDataException($"Source is smaller than a table header ({reader.Size} < {headerSize} bytes)");
                var header = (await reader.GetBlock(0, (uint)headerSize)).Span.Cast<byte, TableHeader>()[0];

                // version 1 tables encode strings with 2 byte length prefixes, version 2 with 4 -
                // both layouts are otherwise identical and readable (see ReadStrings for decoding)
                if (header.Version is not (1 or 2))
                    throw new InvalidDataException($"Unsupported table header version {header.Version} (expected 1 or 2)");
                if (header.Orientation != DataTableOrientation.ColumnOriented)
                    throw new InvalidDataException($"Expected a column oriented data table but found {header.Orientation}");
                if (header.ColumnCount == 0)
                    throw new InvalidDataException("Expected data table to contain at least one column");
                if (header.RowCount == 0)
                    throw new InvalidDataException("Expected data table to contain at least one row");
                if (header.InfoSizeBytes % (uint)columnRecordSize != 0)
                    throw new InvalidDataException($"Column info region size {header.InfoSizeBytes} is not a multiple of the column record size ({columnRecordSize} bytes)");

                ValidateRegions(header, reader.Size);

                var columnsBlock = reader.GetBlock(header.InfoOffset, header.InfoSizeBytes);
                var metaDataBlock = reader.GetBlock(header.MetaDataOffset, reader.Size - header.MetaDataOffset);
                await Task.WhenAll(columnsBlock, metaDataBlock);

                if (columnsBlock.Result.Length != header.InfoSizeBytes)
                    throw new InvalidDataException($"Column info block returned {columnsBlock.Result.Length} bytes but the header declares {header.InfoSizeBytes} bytes");
                var columns = columnsBlock.Result.Span.Cast<byte, Column>().ToArray();

                if (columns.Length != header.ColumnCount)
                    throw new InvalidDataException($"Column info block describes {columns.Length} columns but the header declares {header.ColumnCount}");

                // validate per-column data type sizes and that the data region matches the declared layout
                var expectedDataSize = 0ul;
                for (var i = 0; i < columns.Length; i++) {
                    uint size;
                    try {
                        size = columns[i].DataType.GetColumnType().Size;
                    }
                    catch (ArgumentOutOfRangeException ex) {
                        throw new InvalidDataException($"Column {i} has an unrecognised data type ({columns[i].DataType})", ex);
                    }
                    if (columns[i].DataTypeSize != size)
                        throw new InvalidDataException($"Column {i} declares a data type size of {columns[i].DataTypeSize} bytes but {columns[i].DataType} requires {size} bytes");
                    expectedDataSize += (ulong)size * header.RowCount;
                    if (expectedDataSize > uint.MaxValue)
                        throw new InvalidDataException($"Declared data layout exceeds the supported uint byte range after column {i}");
                }
                if (expectedDataSize != header.DataSizeBytes)
                    throw new InvalidDataException($"Data region is {header.DataSizeBytes} bytes but {header.ColumnCount} columns x {header.RowCount} rows requires {expectedDataSize} bytes");

                return new ColumnOrientedDataTable(context, header, columns, metaDataBlock.Result, reader);
            }
            catch (EndOfStreamException ex)
            {
                reader.Dispose();
                throw new InvalidDataException("Source ended before the declared table data or metadata could be read", ex);
            }
            catch
            {
                // don't leak the underlying source if loading or table construction fails
                reader.Dispose();
                throw;
            }
        }

        static void ValidateRegions(TableHeader header, uint sourceSize)
        {
            var headerSize = (long)Unsafe.SizeOf<TableHeader>();

            if (header.MetaDataOffset >= sourceSize)
                throw new InvalidDataException($"Meta data offset {header.MetaDataOffset} leaves no metadata region in the {sourceSize} byte source");

            var regions = new List<(string Name, long Start, long End)> {
                AddRegion("info", header.InfoOffset, header.InfoSizeBytes),
                AddRegion("data", header.DataOffset, header.DataSizeBytes),
                AddRegion("strings", header.StringOffset, header.StringSizeBytes),
                AddRegion("tensors", header.TensorOffset, header.TensorSizeBytes),
                AddRegion("binary data", header.BinaryDataOffset, header.BinaryDataSizeBytes),
                AddRegion("indices", header.IndexOffset, header.IndexSizeBytes),
                AddRegion("weighted indices", header.WeightedIndexOffset, header.WeightedIndexSizeBytes),
                AddRegion("metadata", header.MetaDataOffset, sourceSize - header.MetaDataOffset),
            };

            regions.Sort((a, b) => a.Start == b.Start ? a.End.CompareTo(b.End) : a.Start.CompareTo(b.Start));
            (string Name, long Start, long End)? previous = null;
            foreach (var region in regions) {
                if (region.End > sourceSize)
                    throw new InvalidDataException($"{region.Name} region (offset {region.Start}, size {region.End - region.Start}) does not fit within the {sourceSize} byte source");
                if (region.Start != region.End && region.Start < headerSize)
                    throw new InvalidDataException($"{region.Name} region starts inside the table header");
                if (region.Start == region.End)
                    continue;
                if (previous is { } prev && region.Start < prev.End)
                    throw new InvalidDataException($"{region.Name} region overlaps the {prev.Name} region");
                previous = region;
            }

            static (string, long, long) AddRegion(string name, uint offset, uint size) => (name, offset, (long)offset + size);
        }

        public MetaData MetaData { get; }

        void CreateColumnReaders()
        {
            var prevOffset = _header.DataOffset;
            for (uint i = 1; i < _columns.Length; i++) {
                var prevColumnType = ColumnTypes[i - 1];
                var (prevType, prevSize) = prevColumnType.GetColumnType();
                var nextOffset = checked(prevOffset + prevSize * RowCount);
                CreateColumnReader(prevColumnType, prevType, i - 1, prevOffset, nextOffset - prevOffset);
                prevOffset = nextOffset;
            }
            var lastColumnType = ColumnTypes[_columns.Length - 1];
            var (lastColumnDataType, _) = lastColumnType.GetColumnType();
            CreateColumnReader(lastColumnType, lastColumnDataType, (uint)_columns.Length - 1, prevOffset, _header.DataOffset + _header.DataSizeBytes - prevOffset);
        }

        async Task<List<string>> ReadStrings(uint headerStringOffset, uint headerStringSizeBytes)
        {
            var ret = new List<string>();
            if (headerStringSizeBytes > 0) {
                var data = await _reader.GetBlock(headerStringOffset, headerStringSizeBytes);
                // version one tables encode strings with 2 byte length prefixes, version two with 4
                if (_header.Version == 1)
                    StringCompositeBuffer.Block.Decode2(data.Span, str => ret.Add(new string(str)));
                else
                    StringCompositeBuffer.Block.Decode4(data.Span, str => ret.Add(new string(str)));
            }
            return ret;
        }

        async Task<ReadOnlyMemory<T>> GetBlock<T>(uint start, uint size) where T : unmanaged
        {
            var ret = await _reader.GetBlock(start, size);
            return ret.Cast<byte, T>();
        }

        delegate RT GetItem<T, out RT>(in T item);
        static RT[] Copy<T, RT>(ReadOnlyMemory<T> block, GetItem<T, RT> getItem)
        {
            var index = 0;
            var ret = new RT[block.Length];
            foreach (ref readonly var item in block.Span)
                ret[index++] = getItem(in item);
            return ret;
        }

        protected async ValueTask<ReadOnlyMemory<string>> GetStrings(ReadOnlyMemory<uint> block)
        {
            var data = await GetStringData();
            return Copy(block, (in item) => data[(int)item]);
        }

        protected async ValueTask<ReadOnlyMemory<BinaryData>> GetBinaryData(ReadOnlyMemory<DataRangeColumnType> block)
        {
            var data = await GetBinaryData();
            return Copy(block, (in item) => new BinaryData(data.Slice((int)item.StartIndex, (int)item.Size)));
        }

        protected async ValueTask<ReadOnlyMemory<ReadOnlyVector<float>>> GetVectors(ReadOnlyMemory<DataRangeColumnType> block)
        {
            var data = await GetTensorData();
            return Copy(block, (in item) => new ReadOnlyVector<float>(data.Slice((int)item.StartIndex, (int)item.Size)));
        }

        protected async ValueTask<ReadOnlyMemory<ReadOnlyMatrix<float>>> GetMatrices(ReadOnlyMemory<MatrixColumnType> block)
        {
            var data = await GetTensorData();
            return Copy(block, (in item) => new ReadOnlyMatrix<float>(data.Slice((int)item.StartIndex, (int)item.Size), item.RowCount, item.ColumnCount));
        }

        protected async ValueTask<ReadOnlyMemory<ReadOnlyTensor3D<float>>> Get3DTensors(ReadOnlyMemory<Tensor3DColumnType> block)
        {
            var data = await GetTensorData();
            return Copy(block, (in item) => new ReadOnlyTensor3D<float>(data.Slice((int)item.StartIndex, (int)item.Size), item.Depth, item.RowCount, item.ColumnCount));
        }

        protected async ValueTask<ReadOnlyMemory<ReadOnlyTensor4D<float>>> Get4DTensors(ReadOnlyMemory<Tensor4DColumnType> block)
        {
            var data = await GetTensorData();
            return Copy(block, (in item) => new ReadOnlyTensor4D<float>(data.Slice((int)item.StartIndex, (int)item.Size), item.Count, item.Depth, item.RowCount, item.ColumnCount));
        }

        protected async ValueTask<ReadOnlyMemory<IndexList>> GetIndexLists(ReadOnlyMemory<DataRangeColumnType> block)
        {
            var data = await GetIndices();
            return Copy(block, (in item) => new IndexList(data.Slice((int)item.StartIndex, (int)item.Size)));
        }

        protected async ValueTask<ReadOnlyMemory<WeightedIndexList>> GetWeightedIndexLists(ReadOnlyMemory<DataRangeColumnType> block)
        {
            var data = await GetWeightedIndices();
            return Copy(block, (in item) => new WeightedIndexList(data.Slice((int)item.StartIndex, (int)item.Size)));
        }

        public async ValueTask<ReadOnlyMemory<float>> GetTensorData() => _tensors ??= await GetBlock<float>(_header.TensorOffset, _header.TensorSizeBytes);
        public async ValueTask<ReadOnlyMemory<byte>> GetBinaryData() => _binaryData ??= await GetBlock<byte>(_header.BinaryDataOffset, _header.BinaryDataSizeBytes);
        public async ValueTask<ReadOnlyMemory<uint>> GetIndices() => _indices ??= await GetBlock<uint>(_header.IndexOffset, _header.IndexSizeBytes);
        public async ValueTask<ReadOnlyMemory<WeightedIndexList.Item>> GetWeightedIndices() => _weightedIndices ??= await GetBlock<WeightedIndexList.Item>(_header.WeightedIndexOffset, _header.WeightedIndexSizeBytes);
        public async ValueTask<List<string>> GetStringData() => _strings ??= await ReadStrings(_header.StringOffset, _header.StringSizeBytes);

        public uint RowCount => _header.RowCount;
        public uint ColumnCount => _header.ColumnCount;
        public DataTableOrientation Orientation => _header.Orientation;
        public BrightDataType[] ColumnTypes { get; }
        public MetaData[] ColumnMetaData => _columnMetaData;

        ~ColumnOrientedDataTable()
        {
            InternalDispose();
        }

        public void Dispose()
        {
            GC.SuppressFinalize(this);
            InternalDispose();
        }

        void InternalDispose()
        {
            _reader.Dispose();
        }

        /// <summary>
        /// Saves current meta data into the underlying source
        /// </summary>
        /// <returns></returns>
        public async Task PersistMetaData()
        {
            using var tempBuffer = new MemoryStream();
            using var metaDataWriter = new BinaryWriter(tempBuffer, Encoding.UTF8, true);
            MetaData.WriteTo(metaDataWriter);
            foreach(var item in _columnMetaData)
                item.WriteTo(metaDataWriter);
            metaDataWriter.Flush();

            var data = tempBuffer.GetBuffer();
            var length = (int)tempBuffer.Length;

            // The metadata region runs to the end of the source and carries no length prefix of
            // its own, so a shorter serialization would leave stale bytes behind that a later
            // load could re-parse. Zero-pad to the tracked region size to keep the layout
            // deterministic; a longer serialization extends the underlying source when the
            // reader supports growth (file-backed and growable memory-backed readers).
            var writeLength = Math.Max((long)length, (long)_metaDataSize);
            if (writeLength > int.MaxValue)
                throw new OverflowException($"Serialized metadata length {writeLength} exceeds the supported byte array range");
            var memory = new byte[writeLength];
            Array.Copy(data, memory, length);

            await _reader.Update(_header.MetaDataOffset, memory);
            _metaDataSize = (uint)writeLength;
        }

        public IReadOnlyBufferWithMetaData[] GetColumns(params uint[] columnIndices)
        {
            IReadOnlyBufferWithMetaData[] ret;
            if (columnIndices.Length == 0) {
                ret = new IReadOnlyBufferWithMetaData[ColumnCount];
                for (uint i = 0; i < ColumnCount; i++)
                    ret[i] = GetColumn(i);
            }
            else {
                var ind = 0;
                ret = new IReadOnlyBufferWithMetaData[columnIndices.Length];
                foreach(var index in columnIndices)
                    ret[ind++] = GetColumn(index);
            }

            return ret;
        }

        public void SetTensorMappers(
            BlockMapper<DataRangeColumnType, ReadOnlyVector<float>> vectorMapper,
            BlockMapper<MatrixColumnType, ReadOnlyMatrix<float>> matrixMapper,
            BlockMapper<Tensor3DColumnType, ReadOnlyTensor3D<float>> tensor3DMapper,
            BlockMapper<Tensor4DColumnType, ReadOnlyTensor4D<float>> tensor4DMapper
        )
        {
            _vectorMapper = vectorMapper;
            _matrixMapper = matrixMapper;
            _tensor3DMapper = tensor3DMapper;
            _tensor4DMapper = tensor4DMapper;
            // Rebuild the base readers and clear the converted column cache as one atomic
            // step with respect to GetColumn<T> - holding _columnLock across both means a
            // concurrent GetColumn<T> can never interleave between capturing an old reader
            // and caching a wrapper for it after the clear.
            lock (_columnLock) {
                CreateColumnReaders();
                _columnCache.Clear();
            }
        }

        public BrightDataContext Context { get; }
        public Task<GenericTableRow[]> GetRows(params uint[] rowIndices) => ExtensionMethods.GetRows(this, rowIndices);
        public Task<GenericTableRow> this[uint index] => this.GetRow(index);
        public IAsyncEnumerable<GenericTableRow> EnumerateRows() => ExtensionMethods.EnumerateRows(this);

        public Task<T> Get<T>(uint columnIndex, uint rowIndex) where T: notnull
        {
            ValidateColumnIndex(columnIndex);
            var column = _columnReader[columnIndex];
            if (column.DataType != typeof(T))
                throw new ArgumentException($"Column {columnIndex} is {column.DataType} but requested {typeof(T)}");
            var reader = (IReadOnlyBuffer<T>)column;
            return reader.GetItem(rowIndex);
        }

        public Task<T[]> Get<T>(uint columnIndex, params uint[] rowIndices) where T: notnull
        {
            ValidateColumnIndex(columnIndex);
            var column = _columnReader[columnIndex];
            if (column.DataType != typeof(T))
                throw new ArgumentException($"Column {columnIndex} is {column.DataType} but requested {typeof(T)}");
            var reader = (IReadOnlyBuffer<T>)column;
            return reader.GetItems(rowIndices);
        }

        // Factories that create the typed column reader for each supported block type
        static readonly Dictionary<Type, Func<IByteBlockReader, MetaData, uint, uint, uint, IReadOnlyBufferWithMetaData>> BlockReaderFactories = new()
        {
            [typeof(bool)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<bool>(reader, metaData, offset, size, blockSize),
            [typeof(sbyte)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<sbyte>(reader, metaData, offset, size, blockSize),
            [typeof(byte)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<byte>(reader, metaData, offset, size, blockSize),
            [typeof(short)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<short>(reader, metaData, offset, size, blockSize),
            [typeof(ushort)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<ushort>(reader, metaData, offset, size, blockSize),
            [typeof(int)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<int>(reader, metaData, offset, size, blockSize),
            [typeof(uint)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<uint>(reader, metaData, offset, size, blockSize),
            [typeof(long)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<long>(reader, metaData, offset, size, blockSize),
            [typeof(ulong)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<ulong>(reader, metaData, offset, size, blockSize),
            [typeof(float)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<float>(reader, metaData, offset, size, blockSize),
            [typeof(double)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<double>(reader, metaData, offset, size, blockSize),
            [typeof(decimal)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<decimal>(reader, metaData, offset, size, blockSize),
            [typeof(DateTime)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<DateTime>(reader, metaData, offset, size, blockSize),
            [typeof(TimeOnly)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<TimeOnly>(reader, metaData, offset, size, blockSize),
            [typeof(DateOnly)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<DateOnly>(reader, metaData, offset, size, blockSize),
            [typeof(DataRangeColumnType)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<DataRangeColumnType>(reader, metaData, offset, size, blockSize),
            [typeof(MatrixColumnType)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<MatrixColumnType>(reader, metaData, offset, size, blockSize),
            [typeof(Tensor3DColumnType)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<Tensor3DColumnType>(reader, metaData, offset, size, blockSize),
            [typeof(Tensor4DColumnType)] = static (reader, metaData, offset, size, blockSize) => new BlockReaderReadOnlyBuffer<Tensor4DColumnType>(reader, metaData, offset, size, blockSize),
        };

        void CreateColumnReader(BrightDataType dataType, Type type, uint columnIndex, uint offset, uint size)
        {
            if (!BlockReaderFactories.TryGetValue(type, out var factory))
                throw new NotImplementedException($"{type} is not a supported column type");
            var reader = factory(_reader, _columnMetaData[columnIndex], offset, size, ReaderBlockSize);

            _columnReader[columnIndex] = dataType switch {
                BrightDataType.String            => new MappedReadOnlyBuffer<uint, string>((IReadOnlyBufferWithMetaData<uint>)reader, GetStrings),
                BrightDataType.BinaryData        => new MappedReadOnlyBuffer<DataRangeColumnType, BinaryData>((IReadOnlyBufferWithMetaData<DataRangeColumnType>)reader, GetBinaryData),
                BrightDataType.IndexList         => new MappedReadOnlyBuffer<DataRangeColumnType, IndexList>((IReadOnlyBufferWithMetaData<DataRangeColumnType>)reader, GetIndexLists),
                BrightDataType.WeightedIndexList => new MappedReadOnlyBuffer<DataRangeColumnType, WeightedIndexList>((IReadOnlyBufferWithMetaData<DataRangeColumnType>)reader, GetWeightedIndexLists),
                BrightDataType.Vector            => new MappedReadOnlyBuffer<DataRangeColumnType, ReadOnlyVector<float>>((IReadOnlyBufferWithMetaData<DataRangeColumnType>)reader, _vectorMapper),
                BrightDataType.Matrix            => new MappedReadOnlyBuffer<MatrixColumnType, ReadOnlyMatrix<float>>((IReadOnlyBufferWithMetaData<MatrixColumnType>)reader, _matrixMapper),
                BrightDataType.Tensor3D          => new MappedReadOnlyBuffer<Tensor3DColumnType, ReadOnlyTensor3D<float>>((IReadOnlyBufferWithMetaData<Tensor3DColumnType>)reader, _tensor3DMapper),
                BrightDataType.Tensor4D          => new MappedReadOnlyBuffer<Tensor4DColumnType, ReadOnlyTensor4D<float>>((IReadOnlyBufferWithMetaData<Tensor4DColumnType>)reader, _tensor4DMapper),
                _                                => reader
            };
        }

        public IReadOnlyBufferWithMetaData<T> GetColumn<T>(uint index)
            where T: notnull
        {
            ValidateColumnIndex(index);
            var typeofT = typeof(T);
            var key = (index, typeofT);

            // The lock serializes the reader capture, cache lookup and cache insert against
            // SetTensorMappers' rebuild + clear so a wrapper over a replaced reader can
            // never be inserted after the clear. ConvertToBuffer only allocates wrapper
            // objects (no I/O) so the critical section stays cheap.
            lock (_columnLock) {
                var reader = _columnReader[index];

                if (reader.DataType == typeofT)
                    return (IReadOnlyBufferWithMetaData<T>)reader;

                if (_columnCache.TryGetValue(key, out var cached))
                    return (IReadOnlyBufferWithMetaData<T>)cached;

                // ConvertToBuffer handles object/string/numeric conversions and throws a
                // descriptive NotImplementedException when the conversion is unsupported
                var ret = new ReadOnlyBufferMetaDataWrapper<T>(reader.ConvertToBuffer<T>(), _columnMetaData[index]);
                _columnCache[key] = ret;
                return ret;
            }
        }

        void ValidateColumnIndex(uint index)
        {
            if (index >= ColumnCount)
                throw new ArgumentOutOfRangeException(nameof(index), $"Column index {index} is out of range - the table has {ColumnCount} columns");
        }

        public IReadOnlyBufferWithMetaData GetColumn(uint index)
        {
            ValidateColumnIndex(index);
            return _columnReader[index];
        }

        public IDataDimension[] Dimensions
        {
            get
            {
                var len = _columns.Length;
                var ret = new IDataDimension[len];
                for (var i = 0; i < len; i++)
                    ret[i] = new TableDataDimension(_columns[i].DataType, _columnReader[i]);
                return ret;
            }
        }
    }
}
