using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BrightData.Buffer.Operations
{
    /// <summary>
    /// Notification from an aggregate operation
    /// </summary>
    /// <param name="count"></param>
    /// <param name="notify"></param>
    /// <param name="msg"></param>
    /// <param name="ct"></param>
    class AggregateNotification(int count, INotifyOperationProgress notify, string? msg, CancellationToken ct)
        : INotifyOperationProgress
    {
        readonly Guid                    _id = Guid.NewGuid();
        readonly object                  _lock = new();
        readonly Dictionary<Guid, float> _taskProgress = [];
        readonly HashSet<Guid>           _completed = [];
        int                              _progressNotifications = 0;

        public void OnStartOperation(Guid operationId, string? msg1 = null)
        {
            bool fireStart;
            lock (_lock) {
                _taskProgress[operationId] = 0f;
                fireStart = count > 0 && _taskProgress.Count == count;
            }
            if (fireStart)
                notify.OnStartOperation(_id, msg);
        }

        public void OnOperationProgress(Guid operationId, float progressPercent)
        {
            // Operations run concurrently, so all state mutations must be locked
            float? aggregate = null;
            lock (_lock) {
                _taskProgress[operationId] = progressPercent;
                if (count > 0 && ++_progressNotifications % count == 0)
                    aggregate = _taskProgress.Values.Average();
            }
            if (aggregate.HasValue)
                notify.OnOperationProgress(_id, aggregate.Value);
        }

        public void OnCompleteOperation(Guid operationId, bool wasCancelled)
        {
            bool fireComplete;
            lock (_lock) {
                _taskProgress[operationId] = 1f;
                fireComplete = _completed.Add(operationId) && _completed.Count == count;
            }
            if (fireComplete)
                notify.OnCompleteOperation(_id, ct.IsCancellationRequested);
        }

        public void OnMessage(string _)
        {
            // ignore
        }
    }

    /// <summary>
    /// Aggregate operations run multiple operations as one concurrently
    /// </summary>
    /// <param name="operations"></param>
    internal class AggregateOperation(IOperation[] operations) : IOperation
    {
        public Task Execute(INotifyOperationProgress? notify = null, string? msg = null, CancellationToken ct = default)
        {
            if (notify != null)
                notify = new AggregateNotification(operations.Length, notify, msg, ct);
            return Task.WhenAll(operations.Select(x => x.Execute(notify, null, ct)));
        }
    }
}
