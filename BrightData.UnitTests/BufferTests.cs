using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using BrightData.Buffer;
using BrightData.Buffer.ByteBlockReaders;
using BrightData.Buffer.Operations;
using BrightData.Buffer.Operations.Conversion;
using BrightData.Buffer.ReadOnly;
using BrightData.Buffer.ReadOnly.Helper;
using BrightData.Buffer.Vectorisation;
using BrightData.Types;
using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightData.UnitTests
{
    public class BufferTests : UnitTestBase
    {
        public class TempData(Guid id, MemoryStream data) : IByteBlockSource
        {
            public void Dispose()
            {
                GC.SuppressFinalize(this);
                data.Dispose();
            }

            public uint Size => (uint)data.Length;
            public Guid Id { get; } = id;

            public void Write(ReadOnlySpan<byte> data1, uint offset)
            {
                data.Seek(offset, SeekOrigin.Begin);
                data.Write(data1);
            }

            public ValueTask WriteAsync(ReadOnlyMemory<byte> data1, uint offset)
            {
                data.Seek(offset, SeekOrigin.Begin);
                return data.WriteAsync(data1);
            }

            public uint Read(Span<byte> data1, uint offset)
            {
                data.Seek(offset, SeekOrigin.Begin);
                return (uint)data.Read(data1);
            }

            public async Task<uint> ReadAsync(Memory<byte> data1, uint offset)
            {
                data.Seek(offset, SeekOrigin.Begin);
                var ret = await data.ReadAsync(data1);
                return (uint)ret;
            }
        }
        public class InMemoryStreamProvider : IProvideByteBlocks
        {
            readonly Dictionary<Guid, TempData> _data = [];

            public void Dispose()
            {
                GC.SuppressFinalize(this);
                Clear();
            }

            public IByteBlockSource Get(Guid id)
            {
                if (!_data.TryGetValue(id, out var ret))
                    _data.Add(id, ret = new(id, new MemoryStream()));
                return ret;
            }

            public void Clear()
            {
                foreach (var item in _data)
                    item.Value.Dispose();
                _data.Clear();
            }
        }
        readonly InMemoryStreamProvider _streamProvider = new();

        record TestClass : IHaveDataAsReadOnlyByteSpan
        {
            readonly byte[] _data;

            public TestClass(ReadOnlySpan<byte> data)
            {
                _data = data.ToArray();
            }

            public ReadOnlySpan<byte> DataAsBytes => _data;
            public override string ToString()
            {
                return String.Join(", ", _data);
            }
        }

        [Fact]
        public void TestIncrementingBlockSizes()
        {
            var uintBuffer = _streamProvider.CreateCompositeBuffer<uint>(blockSize: 2, maxBlockSize: 32, maxInMemoryBlocks:128);
            for (var i = 0U; i < 1024; i++)
                uintBuffer.Append(i);
            var blockSizes = uintBuffer.BlockSizes;
            blockSizes.Sum(x => x).Should().Be(1024);
            blockSizes[0].Should().Be(2);
            blockSizes[1].Should().Be(4);
            blockSizes[2].Should().Be(8);
            blockSizes[3].Should().Be(16);
            blockSizes[4].Should().Be(32);
            blockSizes[5].Should().Be(32);
        }

        [Fact]
        public void TestDistinctCount()
        {
            var uintBuffer = _streamProvider.CreateCompositeBuffer<uint>(32, 32, 32, 32);
            for (var i = 0U; i < 8; i++)
                uintBuffer.Append(i);
            uintBuffer.DistinctItems.Should().Be(8);

            for (var i = 8U; i < 32; i++)
                uintBuffer.Append(i);
            uintBuffer.DistinctItems.Should().Be(32);

            uintBuffer.Append(32U);
            uintBuffer.DistinctItems.Should().BeNull();
        }

        [Fact]
        public async Task VectorBuffer()
        {
            var data = new[] {
                new TestClass([1, 2, 3]),
                new TestClass([4, 5, 6]),
                new TestClass([7, 8, 9])
            };
            var vectorBuffer = _streamProvider.CreateCompositeBuffer<TestClass>(x => new(x), blockSize: 2, maxBlockSize: 2, maxInMemoryBlocks:0);
            vectorBuffer.Append(data);
            var index = 0;
            await vectorBuffer.ForEachBlock(x => {
                foreach (var item in x) {
                    item.DataAsBytes.ToArray().Should().Equal(data[index].DataAsBytes.ToArray());
                    index++;
                }
            });
            index.Should().Be(3);
        }

        [Fact]
        public async Task StringBuffer()
        {
            var data = new[] {
                "this is a test",
                "this is another test",
                "this is a final test",
                "this is a test",
            };
            var stringBuffer = _streamProvider.CreateCompositeBuffer(blockSize: 2, maxBlockSize: 2, maxInMemoryBlocks:0, 128);
            stringBuffer.Append(data);
            var index = 0;
            for (uint i = 0, len = (uint)stringBuffer.BlockSizes.Length; i < len; i++) {
                var block = await stringBuffer.GetTypedBlock(i);
                foreach (var item in block.ToArray())
                    item.Should().Be(data[index++]);
            }

            index = 0;
            await foreach (var item in stringBuffer)
                item.Should().Be(data[index++]);
         
            stringBuffer.CanEncode().Should().BeTrue();
            var (table, encoded) = stringBuffer.Encode();
            encoded.Size.Should().Be(4);
            table.Length.Should().Be(3);
        }

        [Fact]
        public async Task IntBuffer()
        {
            var intBuffer = _streamProvider.CreateCompositeBuffer<int>(blockSize: 2, maxBlockSize: 2, maxInMemoryBlocks:0);
            intBuffer.Append(1);
            intBuffer.Append(new ReadOnlySpan<int>([2, 3]));
            var index = 0;
            await intBuffer.ForEachBlock(block => {
                foreach (var num in block)
                    num.Should().Be(++index);
            });
            var test = await intBuffer.ToNumeric();
            test.DataType.Should().Be(typeof(sbyte));

            index = 0;
            await foreach (var item in intBuffer)
                item.Should().Be(++index);
            index = 0;
            for (uint i = 0, len = (uint)intBuffer.BlockSizes.Length; i < len; i++) {
                var block = await intBuffer.GetTypedBlock(i);
                foreach(var item in block.ToArray())
                    item.Should().Be(++index);
            }
            var table = await _context.CreateTableInMemory(null, intBuffer);
            var column = (await table.GetColumn<int>(0).AsReadOnlySequence()).ToArray();
            index = 0;
            foreach (var item in column)
            {
                item.Should().Be(++index);
            }
        }

        /// <summary>
        /// Buffer size configurations to test
        /// </summary>
        public static readonly (int numItems, int bufferSize, int maxBufferSize, int inMemoryReadSize, int numDistinct)[] Configurations = [
            (32768, 1024, 32768, 256, 4),
            (32768, 32768, 32768, 1024, 1024),
            (32768, 128, 1024, 32768, 32768)
        ];

        [Fact]
        public Task IntBuffer2()
        {
            return StructTests(i => (int)i);
        }

        [Fact]
        public Task FloatBuffer2()
        {
            return StructTests(i => (float)i);
        }

        [Fact]
        public Task IndexListBuffer2()
        {
            return ObjectTests(i => IndexList.Create(i), x => new(x));
        }

        [Fact]
        public Task WeightedIndexListBuffer2()
        {
            return ObjectTests(i => WeightedIndexList.Create((i, 1f)), x => new(x));
        }

        [Fact]
        public async Task StringBuffer2()
        {
            foreach (var (numItems, bufferSize, maxBufferSize, inMemoryReadSize, numDistinct) in Configurations)
                await StringBufferReadWriteTest((uint)numItems, bufferSize, maxBufferSize, (uint)inMemoryReadSize, (ushort)numDistinct, i => i.ToString());
        }

        [Fact]
        public async Task InMemoryBuffer()
        {
            var buffer = 8U.CreateInMemoryBuffer<int>(32);
            for(var i = 0; i < 32; i++)
                buffer.Append(i);
            var buffer2 = buffer.Map(x => x * 2);
            (await buffer2.GetItem(1)).Should().Be(2);
            var strings = await buffer2.ToStringBuffer().ToArray();
            strings[31].Should().Be("62");
        }

        async Task ObjectTests<T>(Func<uint, T> indexTranslator, CreateFromReadOnlyByteSpan<T> createItem) where T : IHaveDataAsReadOnlyByteSpan
        {
            foreach (var (numItems, bufferSize, maxBufferSize, inMemoryReadSize, numDistinct) in Configurations)
                await ObjectBufferReadWriteTest((uint)numItems, bufferSize, maxBufferSize, (uint)inMemoryReadSize, (ushort)numDistinct, indexTranslator, createItem);
        }

        async Task StructTests<T>(Func<uint, T> indexTranslator) where T : unmanaged
        {
            foreach (var (numItems, bufferSize, maxBufferSize, inMemoryReadSize, numDistinct) in Configurations)
                await StructBufferReadWriteTest((uint)numItems, bufferSize, maxBufferSize, (uint)inMemoryReadSize, (ushort)numDistinct, indexTranslator);
        }

        async Task StringBufferReadWriteTest(uint numItems, int bufferSize, int maxBufferSize, uint inMemorySize, ushort numDistinct, Func<uint, string> indexTranslator)
        {
            var buffer = _streamProvider.CreateCompositeBuffer(bufferSize, maxBufferSize, inMemorySize, numDistinct);
            for (uint i = 0; i < numItems; i++)
                buffer.Append(indexTranslator(i));

            using var stream = new MemoryStream();
            buffer.WriteTo(stream).Wait();
            stream.Seek(0, SeekOrigin.Begin);

            uint index = 0;
            var bufferReader = stream.GetReadOnlyStringCompositeBuffer();
            await foreach (var item in bufferReader)
                item.Should().Be(indexTranslator(index++));
        }

        async Task ObjectBufferReadWriteTest<T>(uint numItems, int bufferSize, int maxBufferSize, uint inMemorySize, ushort numDistinct, Func<uint, T> indexTranslator, CreateFromReadOnlyByteSpan<T> createItem) 
            where T : IHaveDataAsReadOnlyByteSpan
        {
            var buffer = _streamProvider.CreateCompositeBuffer(createItem, bufferSize, maxBufferSize, inMemorySize, numDistinct);
            for (uint i = 0; i < numItems; i++)
                buffer.Append(indexTranslator(i));

            using var stream = new MemoryStream();
            buffer.WriteTo(stream).Wait();
            stream.Seek(0, SeekOrigin.Begin);

            uint index = 0;
            var bufferReader = stream.GetReadOnlyCompositeBuffer(createItem);
            await foreach (var item in bufferReader) {
                var comparison = indexTranslator(index++);
                item.Should().BeEquivalentTo(comparison);
            }
        }

        async Task StructBufferReadWriteTest<T>(uint numItems, int bufferSize, int maxBufferSize, uint inMemorySize, ushort numDistinct, Func<uint, T> indexTranslator) where T : unmanaged
        {
            var buffer = _streamProvider.CreateCompositeBuffer<T>(bufferSize, maxBufferSize, inMemorySize, numDistinct);
            for (uint i = 0; i < numItems; i++)
                buffer.Append(indexTranslator(i));

            using var stream = new MemoryStream();
            buffer.WriteTo(stream).Wait();
            stream.Seek(0, SeekOrigin.Begin);

            uint index = 0;
            var bufferReader = stream.GetReadOnlyCompositeBuffer<T>();
            await foreach (var item in bufferReader)
                item.Should().Be(indexTranslator(index++));
        }

        // ═══════════════════════════════════════════════════════════
        // Regression tests for bugs found during code review
        // ═══════════════════════════════════════════════════════════

        [Fact]
        public async Task ManagedCompositeBuffer_SpilledToTempFile_RoundTrips()
        {
            var data = new[] {
                new TestClass([1, 2, 3]),
                new TestClass([4, 5, 6]),
                new TestClass([7, 8, 9]),
                new TestClass([10, 11, 12])
            };
            var buffer = _streamProvider.CreateCompositeBuffer<TestClass>(x => new(x), blockSize: 2, maxBlockSize: 2, maxInMemoryBlocks: 0);
            buffer.Append(data);

            // ForEachBlock must read spilled blocks correctly
            var index = 0;
            await buffer.ForEachBlock(block =>
            {
                foreach (var item in block)
                {
                    item.DataAsBytes.ToArray().Should().Equal(data[index].DataAsBytes.ToArray());
                    index++;
                }
            });
            index.Should().Be(4);

            // EnumerateAllTyped must read spilled blocks correctly
            index = 0;
            await foreach (var item in buffer.EnumerateAllTyped())
            {
                item.DataAsBytes.ToArray().Should().Equal(data[index].DataAsBytes.ToArray());
                index++;
            }
            index.Should().Be(4);

            // GetTypedBlock must read spilled blocks correctly
            index = 0;
            for (uint i = 0, len = (uint)buffer.BlockSizes.Length; i < len; i++)
            {
                var block = await buffer.GetTypedBlock(i);
                foreach (var item in block.ToArray())
                {
                    item.DataAsBytes.ToArray().Should().Equal(data[index].DataAsBytes.ToArray());
                    index++;
                }
            }
            index.Should().Be(4);
        }

        [Fact]
        public async Task VectoriseBuffers_MoreRowsThanColumns()
        {
            var b1 = 8U.CreateInMemoryBuffer<float>(32);
            var b2 = 8U.CreateInMemoryBuffer<float>(32);
            var b3 = 8U.CreateInMemoryBuffer<float>(32);
            for (uint i = 0; i < 5; i++)
            {
                b1.Append(i);
                b2.Append(i * 2);
                b3.Append(i * 3);
            }
            IReadOnlyBuffer[] buffers = [b1, b2, b3];

            var vectors = await buffers.Vectorise(_streamProvider);

            vectors.Size.Should().Be(5);
            var v2 = await vectors.GetItem(2);
            v2.Size.Should().Be(3);
            v2[0].Should().Be(2f);
            v2[1].Should().Be(4f);
            v2[2].Should().Be(6f);
        }

        [Fact]
        public async Task VectoriseBuffers_FewerRowsThanColumns()
        {
            var b1 = 8U.CreateInMemoryBuffer<float>(32);
            var b2 = 8U.CreateInMemoryBuffer<float>(32);
            var b3 = 8U.CreateInMemoryBuffer<float>(32);
            b1.Append(1f);
            b2.Append(2f);
            b3.Append(3f);
            IReadOnlyBuffer[] buffers = [b1, b2, b3];

            var vectors = await buffers.Vectorise(_streamProvider);

            vectors.Size.Should().Be(1);
            var v0 = await vectors.GetItem(0);
            v0.Size.Should().Be(3);
            v0[0].Should().Be(1f);
            v0[1].Should().Be(2f);
            v0[2].Should().Be(3f);
        }

        [Fact]
        public async Task BlockBufferWriter_MultipleRounds_AppendsCorrectData()
        {
            var buffer = 8U.CreateInMemoryBuffer<int>(64);
            var writer = buffer.AsBufferWriter<int>(4);

            for (var round = 0; round < 3; round++)
            {
                var span = writer.GetSpan(2);
                span[0] = round * 100;
                span[1] = round * 100 + 1;
                writer.Advance(2);
            }

            var items = await buffer.ToArray<int>();
            items.Should().Equal(0, 1, 100, 101, 200, 201);
        }

        [Fact]
        public async Task BlockBufferWriter_SizeHintLargerThanRemainingCapacity_GrowsBuffer()
        {
            var buffer = 8U.CreateInMemoryBuffer<int>(64);
            var writer = buffer.AsBufferWriter<int>(4);

            var span = writer.GetSpan(2);
            span[0] = 7;
            span[1] = 8;
            writer.Advance(2);

            var span2 = writer.GetSpan(10);
            span2.Length.Should().BeGreaterThanOrEqualTo(10);
            for (var i = 0; i < 10; i++)
                span2[i] = i;
            writer.Advance(10);

            var items = await buffer.ToArray<int>();
            items.Should().Equal(7, 8, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9);
        }

        [Fact]
        public async Task BlockBufferWriter_GetMemory_CommitsWrittenRegion()
        {
            var buffer = 8U.CreateInMemoryBuffer<int>(64);
            var writer = buffer.AsBufferWriter<int>(4);

            var memory = writer.GetMemory(2);
            memory.Span[0] = 1;
            memory.Span[1] = 2;
            writer.Advance(2);

            var memory2 = writer.GetMemory(2);
            memory2.Span[0] = 3;
            memory2.Span[1] = 4;
            writer.Advance(2);

            var items = await buffer.ToArray<int>();
            items.Should().Equal(1, 2, 3, 4);
        }

        [Fact]
        public async Task CompositeBuffer_SpanAppend_HonoursConstraintValidator()
        {
            var buffer = _streamProvider.CreateCompositeBuffer<int>(4, 32);
            buffer.ConstraintValidator = new RejectEvenValidator();

            // Single-item appends already honour the validator
            buffer.Append(2);
            (await buffer.ToArray<int>()).Should().BeEmpty();

            // Span appends must honour it too
            buffer.Append(new int[] { 4, 6, 8 });
            (await buffer.ToArray<int>()).Should().BeEmpty();

            buffer.Append(new int[] { 1, 2, 3, 4 });
            (await buffer.ToArray<int>()).Should().Equal(1, 3);
            buffer.Size.Should().Be(2);
        }

        [Fact]
        public async Task CompositeBuffer_BulkAppend_DistinctCountMatchesSingleAppend()
        {
            var single = _streamProvider.CreateCompositeBuffer<uint>(32, 32, 32, 32);
            var bulk = _streamProvider.CreateCompositeBuffer<uint>(32, 32, 32, 32);

            for (uint i = 0; i < 32; i++)
            {
                single.Append(i);
                bulk.Append(new uint[] { i });
            }

            single.DistinctItems.Should().Be(32);
            bulk.DistinctItems.Should().Be(32);
        }

        [Fact]
        public void OffsetAndSize_RangeSemantics_AreHalfOpen()
        {
            var range = new OffsetAndSize(0, 10);

            range.Intersects(0).Should().BeTrue();
            range.Intersects(9).Should().BeTrue();
            range.Intersects(10).Should().BeFalse();

            range.Contains(new OffsetAndSize(0, 10)).Should().BeTrue();
            range.Contains(new OffsetAndSize(2, 5)).Should().BeTrue();
            range.Contains(new OffsetAndSize(10, 5)).Should().BeFalse();
            range.Contains(new OffsetAndSize(0, 11)).Should().BeFalse();
        }

        [Fact]
        public void OneHotVectoriser_OversizedCategoryDoesNotPoisonTable()
        {
            var vectoriser = new OneHotVectoriser<string>(2);

            vectoriser.Vectorise("a").ToArray().Should().Equal(1f, 0f);
            vectoriser.Vectorise("b").ToArray().Should().Equal(0f, 1f);

            Assert.Throws<ArgumentException>(() =>
            {
                vectoriser.Vectorise("c");
            });

            // The rejected category must not have polluted the table: retrying must
            // produce the same friendly error, not an index overflow from a poisoned entry
            Assert.Throws<ArgumentException>(() =>
            {
                vectoriser.Vectorise("c");
            });

            vectoriser.Vectorise("a").ToArray().Should().Equal(1f, 0f);
            vectoriser.ReverseVectorise(0).Should().Be("a");
            vectoriser.ReverseVectorise(2).Should().BeNull();
        }

        [Fact]
        public async Task ManyToManyCopy_ProgressStaysWithinBounds()
        {
            var b1 = 2U.CreateInMemoryBuffer<float>(4);
            var b2 = 2U.CreateInMemoryBuffer<float>(4);
            for (uint i = 0; i < 10; i++)
            {
                b1.Append(i);
                b2.Append(i * 10);
            }

            var d1 = _streamProvider.CreateCompositeBuffer<float>(4, 32);
            var d2 = _streamProvider.CreateCompositeBuffer<float>(4, 32);

            IReadOnlyList<IReadOnlyBuffer> from = [b1, b2];
            IReadOnlyList<IAppendToBuffer> to = [d1, d2];

            var copy = new ManyToManyCopy(from, to);
            var spy = new ProgressSpy();

            await copy.Execute(spy);

            spy.StartCount.Should().Be(1);
            spy.CompleteCount.Should().Be(1);
            spy.MaxProgress.Should().BeGreaterThan(0f);
            spy.MaxProgress.Should().BeLessThanOrEqualTo(1f);

            (await d1.ToArray<float>()).Should().Equal(0f, 1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f, 9f);
            (await d2.ToArray<float>()).Should().Equal(0f, 10f, 20f, 30f, 40f, 50f, 60f, 70f, 80f, 90f);
        }

        [Fact]
        public async Task MemoryByteBlockReader_UpdateExtendsBuffer()
        {
            var initial = new byte[] { 1, 2, 3, 4 };
            using var reader = new MemoryByteBlockReader(initial);

            await reader.Update(2, new byte[] { 5, 6, 7 });

            reader.Size.Should().Be(5u);
            var block = await reader.GetBlock(0, 5);
            block.ToArray().Should().Equal(1, 2, 5, 6, 7);
        }

        [Fact]
        public async Task MemoryByteBlockReader_UpdateBeyondEndZeroFillsGap()
        {
            var initial = new byte[] { 1, 2, 3, 4 };
            using var reader = new MemoryByteBlockReader(initial);

            await reader.Update(6, new byte[] { 5, 6 });

            reader.Size.Should().Be(8u);
            var block = await reader.GetBlock(0, 8);
            block.ToArray().Should().Equal(1, 2, 3, 4, 0, 0, 5, 6);
        }

        [Fact]
        public async Task MemoryByteBlockReader_UpdateInPlaceDoesNotChangeSize()
        {
            var initial = new byte[] { 1, 2, 3, 4 };
            using var reader = new MemoryByteBlockReader(initial);

            await reader.Update(1, new byte[] { 9 });

            reader.Size.Should().Be(4u);
            var block = await reader.GetBlock(0, 4);
            block.ToArray().Should().Equal(1, 9, 3, 4);
        }

        [Fact]
        public async Task BlockReaderReadOnlyBuffer_OutOfRangeBlock_Throws()
        {
            var data = new[] { 1, 2, 3, 4, 5, 6 };
            var bytes = MemoryMarshal.AsBytes(data.AsSpan()).ToArray();

            using var reader = new MemoryByteBlockReader(bytes);
            var buffer = new BlockReaderReadOnlyBuffer<int>(reader, new MetaData(), 0, (uint)bytes.Length, 2);

            buffer.BlockCount.Should().Be(3);
            (await buffer.GetTypedBlock(0)).ToArray().Should().Equal(1, 2);
            (await buffer.GetTypedBlock(2)).ToArray().Should().Equal(5, 6);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            {
                _ = await buffer.GetTypedBlock(3);
            });
        }

        // Wraps a reader and forces an async yield inside GetBlock so that
        // concurrent GetTypedBlock calls interleave between cache check and store.
        sealed class DelayingByteBlockReader(IByteBlockReader inner) : IByteBlockReader
        {
            public uint Size => inner.Size;
            public void Dispose() => inner.Dispose();
            public async Task<ReadOnlyMemory<byte>> GetBlock(uint offset, uint numBytes)
            {
                await Task.Yield();
                return await inner.GetBlock(offset, numBytes);
            }
            public Task Update(uint byteOffset, ReadOnlyMemory<byte> data) => inner.Update(byteOffset, data);
        }

        [Fact]
        public async Task BlockReaderReadOnlyBuffer_ConcurrentGetTypedBlock_ReturnsCorrectBlock()
        {
            // Regression test: the single-entry last-block cache used to be read/written
            // without synchronisation, so concurrent callers on a shared buffer could
            // observe _lastBlockIndex for one block while _lastBlock held another
            // block's memory and silently receive the wrong block's data.
            var data = Enumerable.Range(0, 200).ToArray();
            var bytes = MemoryMarshal.AsBytes(data.AsSpan()).ToArray();

            using var inner = new MemoryByteBlockReader(bytes);
            var reader = new DelayingByteBlockReader(inner);
            var buffer = new BlockReaderReadOnlyBuffer<int>(reader, new MetaData(), 0, (uint)bytes.Length, 4);
            buffer.BlockCount.Should().Be(50);

            for (var round = 0; round < 20; round++)
            {
                var tasks = Enumerable.Range(0, 50).Select(async i =>
                {
                    var block = await buffer.GetTypedBlock((uint)i);
                    var values = block.ToArray();
                    values.Should().Equal(data.Skip(i * 4).Take(4));
                });
                await Task.WhenAll(tasks);
            }
        }

        [Fact]
        public async Task MappedReadOnlyBuffer_OutOfRangeBlock_Throws()
        {
            var data = new[] { 1, 2, 3, 4 };
            var bytes = MemoryMarshal.AsBytes(data.AsSpan()).ToArray();

            using var reader = new MemoryByteBlockReader(bytes);
            var inner = new BlockReaderReadOnlyBuffer<int>(reader, new MetaData(), 0, (uint)bytes.Length, 2);
            var mapped = new MappedReadOnlyBuffer<int, long>(inner, indices =>
            {
                var longs = new long[indices.Length];
                for (var i = 0; i < indices.Length; i++)
                    longs[i] = indices.Span[i];
                return new ValueTask<ReadOnlyMemory<long>>(longs);
            });

            mapped.BlockCount.Should().Be(2);
            (await mapped.GetTypedBlock(0)).ToArray().Should().Equal(1L, 2L);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            {
                _ = await mapped.GetTypedBlock(2);
            });
        }

        [Fact]
        public async Task InMemoryBuffer_OutOfRangeBlock_Throws()
        {
            var buffer = 4U.CreateInMemoryBuffer<int>(8);
            for (var i = 0; i < 10; i++)
                buffer.Append(i);

            buffer.BlockSizes.Length.Should().Be(2);
            (await buffer.GetTypedBlock(0)).ToArray().Should().Equal(0, 1, 2, 3);
            (await buffer.GetTypedBlock(1)).ToArray().Should().Equal(4, 5, 6, 7, 8, 9);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            {
                _ = await buffer.GetTypedBlock(2);
            });
        }

        [Fact]
        public async Task TypedIndexer_GetMapping_ToleratesDuplicateToStrings()
        {
            var buffer = 8U.CreateInMemoryBuffer<CollidingKey>(8);
            buffer.Append(new CollidingKey(1));
            buffer.Append(new CollidingKey(2));

            var indexer = new TypedIndexer<CollidingKey>(buffer);
            await indexer.Execute();

            indexer.Size.Should().Be(2);

            var mapping = indexer.GetMapping();
            mapping.Should().HaveCount(1);
            mapping["same"].Should().Be(0);
        }

        [Fact]
        public async Task FileByteBlockReader_AllowsConcurrentReaders()
        {
            var path = Path.GetTempFileName();
            try
            {
                var data = new byte[128];
                new Random(0).NextBytes(data);
                await File.WriteAllBytesAsync(path, data);

                using var reader = new FileByteBlockReader(path);
                reader.Size.Should().Be(128);
                reader.Path.Should().Be(path);

                // A second handle must be able to open the file for reading while the reader is alive
                using (var second = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    second.Length.Should().Be(128);
                }

                var block = await reader.GetBlock(16, 32);
                block.ToArray().Should().Equal(data[16..48]);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public async Task AggregateOperation_AggregatesStartAndCompleteNotifications()
        {
            var operations = Enumerable.Range(0, 4).Select(_ => new NotifyingOperation(10)).ToArray();
            var aggregate = new AggregateOperation(operations);
            var spy = new ProgressSpy();

            await aggregate.Execute(spy, "aggregate");

            spy.StartCount.Should().Be(1);
            spy.CompleteCount.Should().Be(1);
            spy.MaxProgress.Should().BeInRange(0f, 1f);
        }

        [Fact]
        public async Task AggregateOperation_ConcurrentOperations_AreNotCorrupted()
        {
            var operations = Enumerable.Range(0, 16).Select(_ => new NotifyingOperation(64)).ToArray();
            var aggregate = new AggregateOperation(operations);
            var spy = new ProgressSpy();

            // WaitAsync bounds the test so a corrupted (pre-fix) dictionary cannot hang the run forever
            await aggregate.Execute(spy, "stress").WaitAsync(TimeSpan.FromSeconds(30));

            spy.StartCount.Should().Be(1);
            spy.CompleteCount.Should().Be(1);
            spy.MaxProgress.Should().BeInRange(0f, 1f);
        }

        [Fact]
        public void VectorisationModel_WideRowVectorisesCorrectly()
        {
            var data = new WideRowData(200);
            for (uint i = 0; i < 200; i++)
                data.SetValue(i, (float)i);

            var model = new VectorisationModel([new NumericVectoriser<float>(), new NumericVectoriser<float>()]);
            var vector = model.Vectorise(data);

            vector.Length.Should().Be(2);
            vector[0].Should().Be(0f);
            vector[1].Should().Be(1f);
        }
    }

    sealed class RejectEvenValidator : IConstraintValidator<int>
    {
        public bool Allow(in int item) => item % 2 != 0;
    }

    sealed class CollidingKey
    {
        readonly int _id;

        public CollidingKey(int id) => _id = id;

        public override string ToString() => "same";
    }

    sealed class ProgressSpy : INotifyOperationProgress
    {
        public int StartCount { get; private set; }
        public int CompleteCount { get; private set; }
        public float MaxProgress { get; private set; } = float.NegativeInfinity;

        public void OnStartOperation(Guid operationId, string? msg = null) => ++StartCount;

        public void OnOperationProgress(Guid operationId, float progress) => MaxProgress = Math.Max(MaxProgress, progress);

        public void OnCompleteOperation(Guid operationId, bool wasCancelled) => ++CompleteCount;

        public void OnMessage(string msg)
        {
        }
    }

    sealed class NotifyingOperation(int notifications) : IOperation
    {
        public async Task Execute(INotifyOperationProgress? notify = null, string? msg = null, CancellationToken ct = default)
        {
            var id = Guid.NewGuid();
            notify?.OnStartOperation(id, msg);
            for (var i = 1; i <= notifications; i++)
            {
                notify?.OnOperationProgress(id, i / (float)notifications);
                if (i % 8 == 0)
                    await Task.Yield();
            }
            notify?.OnCompleteOperation(id, false);
        }
    }

    sealed class WideRowData(uint size) : ICanRandomlyAccessData
    {
        readonly object?[] _values = new object?[size];

        public uint Size => size;

        public void SetValue(uint index, object value) => _values[index] = value;

        public object this[int index] => _values[index]!;

        public object this[uint index] => _values[index]!;

        public void Dispose()
        {
        }
    }
}
