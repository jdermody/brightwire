using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BrightData.DataTable.Rows;
using BrightData.Parquet;
using BrightData.Types;
using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Parquet;
using Parquet.Data;
using Parquet.Schema;
using Xunit;

namespace BrightData.UnitTests
{
    public class ParquetTests : UnitTestBase
    {
        // ═══════════════════════════════════════════════════════════
        // ExtensionMethods — WriteAsParquet / CreateTableFromParquet
        // ═══════════════════════════════════════════════════════════

        [Fact]
        public async Task WriteAndReadParquet_AllTypes()
        {
            var builder = _context.CreateTableBuilder();
            builder.CreateColumn(BrightDataType.Boolean, "boolean");
            builder.CreateColumn(BrightDataType.SByte, "sbyte");
            builder.CreateColumn(BrightDataType.Date, "date");
            builder.CreateColumn(BrightDataType.Double, "double");
            builder.CreateColumn(BrightDataType.Float, "float");
            builder.CreateColumn(BrightDataType.Int, "int");
            builder.CreateColumn(BrightDataType.Long, "long");
            builder.CreateColumn(BrightDataType.String, "string");
            builder.CreateColumn(BrightDataType.BinaryData, "binary");

            var now = DateTime.UtcNow;
            builder.AddRow(true, (sbyte)100, now, 1.0 / 3, 0.5f, int.MaxValue, long.MaxValue, "test", new BinaryData(new byte[] { 9, 8, 7 }));
            var dataTable = await builder.BuildInMemory();
            dataTable.MetaData.Set("Testing", "Just a test");

            using var memoryStream = new MemoryStream();
            await dataTable.WriteAsParquet(memoryStream);

            var dataTable2 = await _context.CreateTableFromParquet(memoryStream, null);
            dataTable2.MetaData.Get("Testing", string.Empty).Should().Be("Just a test");
            dataTable2.RowCount.Should().Be(dataTable.RowCount);
            dataTable2.ColumnCount.Should().Be(dataTable.ColumnCount);

            for (var i = 0; i < dataTable.ColumnCount; i++)
                dataTable2.ColumnTypes[i].Should().Be(dataTable.ColumnTypes[i]);

            var binaryColumn = await dataTable2.GetColumn<BinaryData>(8).ToArray();
            binaryColumn[0].Should().Be(new BinaryData(new byte[] { 9, 8, 7 }));
        }

        [Fact]
        public async Task WriteAndReadParquet_MultipleRows()
        {
            var builder = _context.CreateTableBuilder();
            builder.CreateColumn(BrightDataType.Int, "id");
            builder.CreateColumn(BrightDataType.String, "name");

            for (int i = 0; i < 10; i++)
                builder.AddRow(i, $"name_{i}");

            var dataTable = await builder.BuildInMemory();

            using var memoryStream = new MemoryStream();
            await dataTable.WriteAsParquet(memoryStream);

            var dataTable2 = await _context.CreateTableFromParquet(memoryStream, null);
            dataTable2.RowCount.Should().Be(10);

            for (int i = 0; i < 10; i++)
            {
                (await dataTable2.Get<int>(0, (uint)i)).Should().Be(i);
                (await dataTable2.Get<string>(1, (uint)i)).Should().Be($"name_{i}");
            }
        }

        // ═══════════════════════════════════════════════════════════
        // ExtensionMethods — LoadParquetDataTableFromStream / File
        // ═══════════════════════════════════════════════════════════

        [Fact]
        public async Task LoadParquetDataTableFromStream_Basic()
        {
            var schema = new ParquetSchema(new DataField<int>("id"), new DataField<string>("city"));
            string[] cities = ["London", "Derby"];

            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1, 2 });
                await groupWriter.WriteAsync(schema.DataFields[1], cities);
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.RowCount.Should().Be(2);

            var citiesColumn = await table.GetColumn(1).ToArray<string>();
            citiesColumn.Should().ContainInOrder(cities);
            (await table.Get<int>(0, 0)).Should().Be(1);
        }

        [Fact]
        public async Task LoadParquetDataTableFromFile_RoundTrip()
        {
            var tempFile = Path.GetTempFileName();
            try
            {
                var schema = new ParquetSchema(new DataField<int>("id"));
                // Write and fully close the file before reading
                await using (var stream = File.Create(tempFile))
                {
                    await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                    using var groupWriter = parquetWriter.CreateRowGroup();
                    await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 100, 200, 300 });
                }
                // stream is now closed and disposed

                var table = await _context.LoadParquetDataTableFromFile(tempFile);
                table.RowCount.Should().Be(3);
                (await table.Get<int>(0, 0)).Should().Be(100);
                (await table.Get<int>(0, 1)).Should().Be(200);
                (await table.Get<int>(0, 2)).Should().Be(300);
            }
            finally
            {
                File.Delete(tempFile);
            }
        }

        [Fact]
        public async Task CreateTableFromParquet_AliasWorks()
        {
            var schema = new ParquetSchema(new DataField<string>("name"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync(schema.DataFields[0], new[] { "hello" });
            }
            stream.Seek(0, SeekOrigin.Begin);

            var table = await _context.CreateTableFromParquet(stream, null);
            table.RowCount.Should().Be(1);
            (await table.Get<string>(0, 0)).Should().Be("hello");
        }

        // ═══════════════════════════════════════════════════════════
        // LoadParquetDataTableFromStream — All non-nullable column types
        // ═══════════════════════════════════════════════════════════

        [Fact]
        public async Task LoadParquet_NonNullable_Bool() => await LoadAndVerifyTypeAsync<bool>(new[] { true, false, true });

        [Fact]
        public async Task LoadParquet_NonNullable_SByte() => await LoadAndVerifyTypeAsync<sbyte>(new sbyte[] { 1, 2, 3 });

        [Fact]
        public async Task LoadParquet_NonNullable_Short() => await LoadAndVerifyTypeAsync<short>(new short[] { 10, 20, 30 });

        [Fact]
        public async Task LoadParquet_NonNullable_Int() => await LoadAndVerifyTypeAsync<int>(new[] { 100, 200, 300 });

        [Fact]
        public async Task LoadParquet_NonNullable_Long() => await LoadAndVerifyTypeAsync<long>(new long[] { 1L, 2L, 3L });

        [Fact]
        public async Task LoadParquet_NonNullable_Byte() => await LoadAndVerifyTypeAsync<byte>(new byte[] { 1, 2, 3 });

        [Fact]
        public async Task LoadParquet_NonNullable_UShort() => await LoadAndVerifyTypeAsync<ushort>(new ushort[] { 1, 2, 3 });

        [Fact]
        public async Task LoadParquet_NonNullable_UInt() => await LoadAndVerifyTypeAsync<uint>(new uint[] { 1, 2, 3 });

        [Fact]
        public async Task LoadParquet_NonNullable_ULong() => await LoadAndVerifyTypeAsync<ulong>(new ulong[] { 1, 2, 3 });

        [Fact]
        public async Task LoadParquet_NonNullable_Float() => await LoadAndVerifyTypeAsync<float>(new float[] { 1.1f, 2.2f, 3.3f });

        [Fact]
        public async Task LoadParquet_NonNullable_Double() => await LoadAndVerifyTypeAsync<double>(new double[] { 1.1, 2.2, 3.3 });

        [Fact]
        public async Task LoadParquet_NonNullable_DateTime()
        {
            var dates = new[] { new DateTime(2020, 1, 1), new DateTime(2021, 6, 15), new DateTime(2022, 12, 31) };
            await LoadAndVerifyTypeAsync<DateTime>(dates);
        }

        [Fact]
        public async Task LoadParquet_NonNullable_String() => await LoadAndVerifyTypeAsync<string>(new[] { "a", "b", "c" });

        [Fact]
        public async Task LoadParquet_NonNullable_Decimal() => await LoadAndVerifyTypeAsync(new[] { 1.5m, 2.25m, 3m });

        async Task LoadAndVerifyTypeAsync<T>(T[] values) where T : notnull
        {
            var fieldName = typeof(T).Name;
            var field = new DataField(fieldName, typeof(T), false, false);
            var schema = new ParquetSchema(field);

            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await WriteGenericAsync(groupWriter, schema.DataFields[0], values);
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.RowCount.Should().Be((uint)values.Length);
            table.ColumnCount.Should().Be(1);

            var col = await table.GetColumn<T>(0).ToArray();
            for (int i = 0; i < values.Length; i++)
                col[i].Should().Be(values[i]);
        }

        // ═══════════════════════════════════════════════════════════
        // LoadParquetDataTableFromStream — Nullable columns
        // ═══════════════════════════════════════════════════════════

        // Regression: nullable columns previously threw
        // "Definition levels buffer is required" because reads always used the
        // non-nullable overload with null definition levels. Nulls are now coerced
        // to the default for the column type on load.
        [Fact]
        public async Task LoadParquet_NullableInt_WithNulls()
        {
            var field = new DataField("value", typeof(int), true, false);
            var schema = new ParquetSchema(field);

            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], (ReadOnlyMemory<int?>)new int?[] { 1, null, 3 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.RowCount.Should().Be(3);
            var col = await table.GetColumn<int>(0).ToArray();
            col.Should().Equal(1, 0, 3);
        }

        [Fact]
        public async Task LoadParquet_NullableInt_NoNulls()
        {
            // A column *declared* nullable requires definition-level aware reads even
            // when it happens to contain no nulls
            var field = new DataField("value", typeof(int), true, false);
            var schema = new ParquetSchema(field);

            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], (ReadOnlyMemory<int?>)new int?[] { 1, 2, 3 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.RowCount.Should().Be(3);
            var col = await table.GetColumn<int>(0).ToArray();
            col.Should().Equal(1, 2, 3);
        }

        [Fact]
        public async Task LoadParquet_NullableInt_MultipleRowGroups()
        {
            var field = new DataField("value", typeof(int), true, false);
            var schema = new ParquetSchema(field);

            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);

                using var group1 = parquetWriter.CreateRowGroup();
                await group1.WriteAsync<int>(schema.DataFields[0], (ReadOnlyMemory<int?>)new int?[] { 1, null });

                using var group2 = parquetWriter.CreateRowGroup();
                await group2.WriteAsync<int>(schema.DataFields[0], (ReadOnlyMemory<int?>)new int?[] { null, 4 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.RowCount.Should().Be(4);
            var col = await table.GetColumn<int>(0).ToArray();
            col.Should().Equal(1, 0, 0, 4);
        }

        [Fact]
        public async Task LoadParquet_NullableString_WithNulls()
        {
            var field = new DataField("name", typeof(string), true, false);
            var schema = new ParquetSchema(field);

            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
#pragma warning disable CS8619 // Parquet.Net writes null entries for nullable string columns despite the annotation
                await groupWriter.WriteAsync(schema.DataFields[0], new string?[] { "hello", null, "world" });
#pragma warning restore CS8619
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.RowCount.Should().Be(3);
            var col = await table.GetColumn<string>(0).ToArray();
            col.Should().Equal("hello", string.Empty, "world");
        }

        [Fact]
        public async Task LoadParquet_NullableBoolean_WithNulls()
        {
            var field = new DataField("flag", typeof(bool), true, false);
            var schema = new ParquetSchema(field);

            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<bool>(schema.DataFields[0], (ReadOnlyMemory<bool?>)new bool?[] { true, null, false });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.RowCount.Should().Be(3);
            var col = await table.GetColumn<bool>(0).ToArray();
            col.Should().Equal(true, false, false);
        }

        [Fact]
        public async Task LoadParquet_NullableDecimal_WithNulls()
        {
            var field = new DataField("amount", typeof(decimal), true, false);
            var schema = new ParquetSchema(field);

            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<decimal>(schema.DataFields[0], (ReadOnlyMemory<decimal?>)new decimal?[] { 1.5m, null, 3m });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.RowCount.Should().Be(3);
            var col = await table.GetColumn<decimal>(0).ToArray();
            col.Should().Equal(1.5m, 0m, 3m);
        }

        // Binary (BYTE_ARRAY) columns map to BrightData BinaryData columns - values round trip
        // through Parquet.Net's byte-array read overload
        [Fact]
        public async Task LoadParquet_BinaryColumn_Loads()
        {
            var field = new DataField("blob", typeof(byte[]), false, false);
            var schema = new ParquetSchema(field);

            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync(schema.DataFields[0], new[] { new byte[] { 1, 2 }, new byte[] { 3 } });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.RowCount.Should().Be(2);
            table.ColumnTypes[0].Should().Be(BrightDataType.BinaryData);
            var col = await table.GetColumn<BinaryData>(0).ToArray();
            col[0].Should().Be(new BinaryData(new byte[] { 1, 2 }));
            col[1].Should().Be(new BinaryData(new byte[] { 3 }));
        }

        // Nullable binary columns: nulls are coerced to the empty blob, consistent with the
        // coercion applied to nullable strings
        [Fact]
        public async Task LoadParquet_NullableBinaryColumn_WithNulls()
        {
            var field = new DataField("blob", typeof(byte[]), true, false);
            var schema = new ParquetSchema(field);

            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
#pragma warning disable CS8619 // Parquet.Net writes null entries for nullable binary columns
                await groupWriter.WriteAsync(schema.DataFields[0], new byte[]?[] { new byte[] { 1 }, null, new byte[] { 3 } });
#pragma warning restore CS8619
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.RowCount.Should().Be(3);
            var col = await table.GetColumn<BinaryData>(0).ToArray();
            col[0].Data.ToArray().Should().Equal(new byte[] { 1 });
            col[1].Should().Be(BinaryData.Empty);
            col[2].Data.ToArray().Should().Equal(new byte[] { 3 });
        }

        [Fact]
        public async Task LoadParquet_BinaryColumn_MultipleRowGroups()
        {
            var field = new DataField("blob", typeof(byte[]), false, false);
            var schema = new ParquetSchema(field);

            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);

                using var group1 = parquetWriter.CreateRowGroup();
                await group1.WriteAsync(schema.DataFields[0], new[] { new byte[] { 1 } });

                using var group2 = parquetWriter.CreateRowGroup();
                await group2.WriteAsync(schema.DataFields[0], new[] { new byte[] { 2, 2 }, new byte[] { 3 } });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.RowCount.Should().Be(3);
            var col = await table.GetColumn<BinaryData>(0).ToArray();
            col[0].Data.ToArray().Should().Equal(new byte[] { 1 });
            col[1].Data.ToArray().Should().Equal(new byte[] { 2, 2 });
            col[2].Data.ToArray().Should().Equal(new byte[] { 3 });
        }

        // ═══════════════════════════════════════════════════════════
        // WriteAsParquet — validation and round trips
        // ═══════════════════════════════════════════════════════════

        [Fact]
        public async Task WriteAndReadParquet_Decimal()
        {
            var builder = _context.CreateTableBuilder();
            builder.CreateColumn(BrightDataType.Decimal, "amount");
            builder.AddRow(1.5m);
            builder.AddRow(2.25m);
            builder.AddRow(3m);
            var dataTable = await builder.BuildInMemory();

            using var memoryStream = new MemoryStream();
            await dataTable.WriteAsParquet(memoryStream);

            var dataTable2 = await _context.CreateTableFromParquet(memoryStream, null);
            dataTable2.RowCount.Should().Be(3);
            dataTable2.ColumnTypes[0].Should().Be(BrightDataType.Decimal);
            var col = await dataTable2.GetColumn<decimal>(0).ToArray();
            col.Should().Equal(1.5m, 2.25m, 3m);
        }

        [Fact]
        public async Task WriteAsParquet_UnsupportedColumnType_Throws()
        {
            var builder = _context.CreateTableBuilder();
            builder.CreateColumn(BrightDataType.IndexList, "targets");
            builder.AddRow(IndexList.Create(1, 2, 3));
            var dataTable = await builder.BuildInMemory();

            using var memoryStream = new MemoryStream();
            var act = () => dataTable.WriteAsParquet(memoryStream);
            var assertions = await act.Should().ThrowAsync<NotSupportedException>();
            assertions.Which.Message.Should().Contain("IndexList");
            // validation happens before the writer is created - nothing is written
            memoryStream.Length.Should().Be(0);
        }

        [Fact]
        public async Task WriteAsParquet_NoColumns_Throws()
        {
            using var dataTable = new EmptyDataTable();
            using var memoryStream = new MemoryStream();
            var act = () => dataTable.WriteAsParquet(memoryStream);
            await act.Should().ThrowAsync<InvalidOperationException>();
        }

        // ═══════════════════════════════════════════════════════════
        // Stream lifecycle
        // ═══════════════════════════════════════════════════════════

        [Fact]
        public async Task LoadParquet_InputStreamRemainsOpen()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1, 2, 3 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.RowCount.Should().Be(3);

            // The reader must be disposed without closing the caller's stream
            stream.CanRead.Should().BeTrue();
            stream.Position = 0;
            var header = new byte[4];
            await stream.ReadExactlyAsync(header);
            System.Text.Encoding.ASCII.GetString(header).Should().Be("PAR1");
        }

        [Fact]
        public async Task LoadParquet_OutputStreamNeedNotBeSeekable()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1, 2 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var output = new NonSeekableWriteStream();
            using var table = await _context.LoadParquetDataTableFromStream(stream, output);
            table.RowCount.Should().Be(2);
            output.Written.Should().NotBeEmpty();
        }

        // ═══════════════════════════════════════════════════════════
        // LoadParquetDataTableFromStream — Properties
        // ═══════════════════════════════════════════════════════════

        [Fact]
        public async Task LoadParquet_MetaData()
        {
            using var stream = new MemoryStream();
            {
                var schema = new ParquetSchema(new DataField<int>("id"));
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                parquetWriter.CustomMetadata = new Dictionary<string, string> { { "author", "test" }, { "version", "1.0" } };
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.MetaData.Get<string>("author", string.Empty).Should().Be("test");
            table.MetaData.Get<string>("version", string.Empty).Should().Be("1.0");
        }

        [Fact]
        public async Task LoadParquet_RowCount()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1, 2, 3, 4, 5 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.RowCount.Should().Be(5);
        }

        [Fact]
        public async Task LoadParquet_ColumnCount()
        {
            var schema = new ParquetSchema(
                new DataField<int>("a"),
                new DataField<string>("b"),
                new DataField<double>("c"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1 });
                await groupWriter.WriteAsync(schema.DataFields[1], new[] { "x" });
                await groupWriter.WriteAsync<double>(schema.DataFields[2], new[] { 1.0 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.ColumnCount.Should().Be(3);
        }

        [Fact]
        public async Task LoadParquet_ColumnTypes()
        {
            var schema = new ParquetSchema(new DataField<int>("a"), new DataField<string>("b"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1 });
                await groupWriter.WriteAsync(schema.DataFields[1], new[] { "x" });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            var types = table.ColumnTypes;
            types.Should().HaveCount(2);
            types[0].Should().Be(BrightDataType.Int);
            types[1].Should().Be(BrightDataType.String);
        }

        [Fact]
        public async Task LoadParquet_Dimensions()
        {
            var schema = new ParquetSchema(new DataField<int>("a"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.Dimensions.Should().HaveCount(1);
        }

        [Fact]
        public async Task LoadParquet_Orientation()
        {
            var schema = new ParquetSchema(new DataField<int>("a"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.Orientation.Should().Be(DataTableOrientation.ColumnOriented);
        }

        // ═══════════════════════════════════════════════════════════
        // LoadParquetDataTableFromStream — GetColumn / Get
        // ═══════════════════════════════════════════════════════════

        [Fact]
        public async Task LoadParquet_GetColumn_Typed()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 10, 20, 30 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            var col = table.GetColumn<int>(0);
            var items = await col.ToArray();
            items.Should().ContainInOrder(10, 20, 30);
        }

        [Fact]
        public async Task LoadParquet_GetColumn_AsObject()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 42 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            var col = table.GetColumn<object>(0);
            var items = await col.ToArray();
            items.Should().ContainSingle();
        }

        [Fact]
        public async Task LoadParquet_GetColumn_AsString()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 42 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            var col = table.GetColumn<string>(0);
            var items = await col.ToArray();
            items.Should().ContainSingle("42");
        }

        [Fact]
        public async Task LoadParquet_Get_SingleItem()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 100, 200, 300 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            (await table.Get<int>(0, 0)).Should().Be(100);
            (await table.Get<int>(0, 1)).Should().Be(200);
            (await table.Get<int>(0, 2)).Should().Be(300);
        }

        [Fact]
        public async Task LoadParquet_Get_MultipleIndices()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 10, 20, 30, 40, 50 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            var items = await table.Get<int>(0, 0, 2, 4);
            items.Should().ContainInOrder(10, 30, 50);
        }

        // ═══════════════════════════════════════════════════════════
        // LoadParquetDataTableFromStream — EnumerateRows / Indexer
        // ═══════════════════════════════════════════════════════════

        [Fact]
        public async Task LoadParquet_EnumerateRows()
        {
            var schema = new ParquetSchema(new DataField<int>("id"), new DataField<string>("name"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1, 2 });
                await groupWriter.WriteAsync(schema.DataFields[1], new[] { "a", "b" });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            var count = 0;
            await foreach (var row in table.EnumerateRows())
            {
                row.Size.Should().Be(2);
                count++;
            }
            count.Should().Be(2);
        }

        [Fact]
        public async Task LoadParquet_Indexer()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 99 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            var row = await table[0];
            row.Size.Should().Be(1);
        }

        [Fact]
        public async Task LoadParquet_GetRows()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1, 2, 3 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            var rows = await table.GetRows(0, 2);
            rows.Should().HaveCount(2);
        }

        // ═══════════════════════════════════════════════════════════
        // Multiple Row Groups
        // ═══════════════════════════════════════════════════════════

        [Fact]
        public async Task LoadParquet_MultipleRowGroups()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);

                using var group1 = parquetWriter.CreateRowGroup();
                await group1.WriteAsync<int>(schema.DataFields[0], new[] { 1, 2, 3 });

                using var group2 = parquetWriter.CreateRowGroup();
                await group2.WriteAsync<int>(schema.DataFields[0], new[] { 4, 5 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            table.RowCount.Should().Be(5);

            var all = await table.GetColumn<int>(0).ToArray();
            all.Should().ContainInOrder(1, 2, 3, 4, 5);
        }

        // ═══════════════════════════════════════════════════════════
        // Loaded columns — Size / BlockSizes / DataType / MetaData
        // ═══════════════════════════════════════════════════════════

        [Fact]
        public async Task LoadedColumn_Size()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1, 2, 3, 4 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            var col = table.GetColumn<int>(0);
            col.Size.Should().Be(4);
        }

        [Fact]
        public async Task LoadedColumn_BlockSizes()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1, 2, 3 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            var col = table.GetColumn<int>(0);
            col.BlockSizes.Should().NotBeEmpty();
        }

        [Fact]
        public async Task LoadedColumn_DataType()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            var col = table.GetColumn<int>(0);
            col.DataType.Should().Be(typeof(int));
        }

        [Fact]
        public async Task LoadedColumn_MetaData()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            var col = table.GetColumn<int>(0);
            col.MetaData.Should().NotBeNull();
        }

        // ═══════════════════════════════════════════════════════════
        // Loaded columns — GetBlock / GetTypedBlock / EnumerateAll
        // ═══════════════════════════════════════════════════════════

        [Fact]
        public async Task LoadedColumn_GetBlock()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 100 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            var col = table.GetColumn<int>(0);
            var block = await col.GetBlock(0);
            block.Should().NotBeNull();
        }

        [Fact]
        public async Task LoadedColumn_GetTypedBlock()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1, 2, 3 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            var col = table.GetColumn<int>(0);
            var block = await col.GetTypedBlock(0);
            block.Length.Should().Be(3);
        }

        [Fact]
        public async Task LoadedColumn_EnumerateAllTyped()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 7, 8, 9 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            var col = table.GetColumn<int>(0);
            var all = await col.ToArray();
            all.Should().ContainInOrder(7, 8, 9);
        }

        [Fact]
        public async Task LoadedColumn_GetAsyncEnumerator()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 10, 20 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            using var table = await _context.LoadParquetDataTableFromStream(stream);
            var col = table.GetColumn<int>(0);
            var count = 0;
            await foreach (var item in col)
                count++;
            count.Should().Be(2);
        }

        // ═══════════════════════════════════════════════════════════
        // Dispose
        // ═══════════════════════════════════════════════════════════

        [Fact]
        public async Task LoadParquet_Dispose()
        {
            var schema = new ParquetSchema(new DataField<int>("id"));
            using var stream = new MemoryStream();
            {
                await using var parquetWriter = await ParquetWriter.CreateAsync(schema, stream);
                using var groupWriter = parquetWriter.CreateRowGroup();
                await groupWriter.WriteAsync<int>(schema.DataFields[0], new[] { 1 });
            }
            stream.Seek(0, SeekOrigin.Begin);

            var table = await _context.LoadParquetDataTableFromStream(stream);
            table.RowCount.Should().Be(1);
            table.Dispose();
        }

        // ═══════════════════════════════════════════════════════════
        // Helpers
        // ═══════════════════════════════════════════════════════════

        static async Task WriteGenericAsync(ParquetRowGroupWriter writer, DataField field, Array values)
        {
            var type = values.GetType().GetElementType()!;
            if (type == typeof(string))
                await writer.WriteAsync(field, (string[])values);
            else if (type == typeof(bool))
                await writer.WriteAsync<bool>(field, (bool[])values);
            else if (type == typeof(sbyte))
                await writer.WriteAsync<sbyte>(field, (sbyte[])values);
            else if (type == typeof(short))
                await writer.WriteAsync<short>(field, (short[])values);
            else if (type == typeof(int))
                await writer.WriteAsync<int>(field, (int[])values);
            else if (type == typeof(long))
                await writer.WriteAsync<long>(field, (long[])values);
            else if (type == typeof(byte))
                await writer.WriteAsync<byte>(field, (byte[])values);
            else if (type == typeof(ushort))
                await writer.WriteAsync<ushort>(field, (ushort[])values);
            else if (type == typeof(uint))
                await writer.WriteAsync<uint>(field, (uint[])values);
            else if (type == typeof(ulong))
                await writer.WriteAsync<ulong>(field, (ulong[])values);
            else if (type == typeof(float))
                await writer.WriteAsync<float>(field, (float[])values);
            else if (type == typeof(double))
                await writer.WriteAsync<double>(field, (double[])values);
            else if (type == typeof(DateTime))
                await writer.WriteAsync<DateTime>(field, (DateTime[])values);
            else if (type == typeof(decimal))
                await writer.WriteAsync<decimal>(field, (decimal[])values);
            else
                throw new NotSupportedException($"Unsupported type: {type}");
        }

        /// <summary>
        /// Minimal column-less table, used to exercise WriteAsParquet's no-columns guard
        /// </summary>
        sealed class EmptyDataTable : IDataTable
        {
            public uint RowCount => 0;
            public uint ColumnCount => 0;
            public DataTableOrientation Orientation => DataTableOrientation.ColumnOriented;
            public BrightDataType[] ColumnTypes => [];
            public MetaData[] ColumnMetaData => [];
            public MetaData MetaData { get; } = new();
            public BrightDataContext Context => throw new NotSupportedException();
            public IDataDimension[] Dimensions => [];
            public void PersistMetaData() => throw new NotSupportedException();
            public IReadOnlyBufferWithMetaData GetColumn(uint index) => throw new NotSupportedException();
            public IReadOnlyBufferWithMetaData<T> GetColumn<T>(uint index) where T : notnull => throw new NotSupportedException();
            public Task<T> Get<T>(uint columnIndex, uint rowIndex) where T : notnull => throw new NotSupportedException();
            public Task<T[]> Get<T>(uint columnIndex, params uint[] rowIndices) where T : notnull => throw new NotSupportedException();
            public Task<GenericTableRow[]> GetRows(params uint[] rowIndices) => throw new NotSupportedException();
            public Task<GenericTableRow> this[uint index] => throw new NotSupportedException();
            public IAsyncEnumerable<GenericTableRow> EnumerateRows() => throw new NotSupportedException();
            public void Dispose() { }
        }

        /// <summary>
        /// Write-only stream that rejects seeks, used to verify the loader does not
        /// require a seekable output stream
        /// </summary>
        sealed class NonSeekableWriteStream : Stream
        {
            readonly MemoryStream _inner = new();
            public byte[] Written => _inner.ToArray();
            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override void Flush() => _inner.Flush();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
            public override void Write(ReadOnlySpan<byte> buffer) => _inner.Write(buffer);
            public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
                => _inner.WriteAsync(buffer, offset, count, cancellationToken);
            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
                => _inner.WriteAsync(buffer, cancellationToken);
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                    _inner.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
