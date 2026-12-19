using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BrightData.Buffer.Operations.Conversion
{
    /// <summary>
    /// Maintains a mapping of types to indices
    /// </summary>
    /// <typeparam name="T"></typeparam>
    internal class TypedIndexer<T> : IOperation, ICanIndex<T>, IAppendBlocks<T> where T : notnull
    {
        readonly BufferCopyOperation<T> _scan;
        readonly Dictionary<T, uint> _index = [];

        public TypedIndexer(IReadOnlyBuffer<T> buffer)
        {
            _scan = new(buffer, this, null);
        }

        public void Append(ReadOnlySpan<T> block)
        {
            foreach (var item in block)
                _index.TryAdd(item, (uint)_index.Count);
        }

        public Task Execute(INotifyOperationProgress? notify = null, string? msg = null, CancellationToken ct = default) => _scan.Execute(notify, msg, ct);
        public uint GetIndex(in T item) => _index[item];
        public uint Size => (uint)_index.Count;
        public Dictionary<string, uint> GetMapping()
        {
            var ret = new Dictionary<string, uint>();
            foreach (var (item, index) in _index)
            {
                // Multiple items can share a ToString() representation - keep the first
                // index assigned to each string so the mapping stays injective on strings
                ret.TryAdd(item.ToString()!, index);
            }
            return ret;
        }
    }
}
