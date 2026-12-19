using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace BrightData.Buffer.ByteBlockReaders
{
    /// <summary>
    /// Reads from a file
    /// </summary>
    internal class FileByteBlockReader : IByteBlockReader
    {
        readonly SafeFileHandle _file;

        public FileByteBlockReader(string path)
        {
            if (!File.Exists(path))
                throw new ArgumentException("Path does not exist on disk", nameof(path));
            Path = path;
            // Access stays read/write because IByteBlockReader.Update is used to persist table metadata,
            // but sharing is relaxed from None so other readers can open the file concurrently
            _file = File.OpenHandle(Path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, FileOptions.Asynchronous | FileOptions.RandomAccess);
            Size = (uint)RandomAccess.GetLength(_file);
        }

        public void Dispose()
        {
            _file.Dispose();
        }

        public async Task<ReadOnlyMemory<byte>> GetBlock(uint offset, uint numBytes)
        {
            if (numBytes == 0)
                return ReadOnlyMemory<byte>.Empty;

            Memory<byte> ret = new(new byte[numBytes]);
            var readOffset = 0;
            do
            {
                readOffset += await RandomAccess.ReadAsync(_file, ret[readOffset..], offset + readOffset);
            } while (readOffset < numBytes);
            return ret;
        }

        public async Task Update(uint byteOffset, ReadOnlyMemory<byte> data)
        {
            await RandomAccess.WriteAsync(_file, data, byteOffset);
            // The write may extend the file - keep Size accurate for subsequent reads
            var length = (uint)RandomAccess.GetLength(_file);
            if (length > Size)
                Size = length;
        }

        public string Path { get; }
        public uint Size { get; private set; }
    }
}
