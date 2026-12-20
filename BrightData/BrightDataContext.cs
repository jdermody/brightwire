using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using BrightData.Helper;
using BrightData.LinearAlgebra;

namespace BrightData
{
    /// <summary>
    /// Bright data context
    /// </summary>
    public class BrightDataContext : ISetLinearAlgebraProvider<float>, IDisposable
    {
        readonly object _lapLock = new();
        readonly object _propertyInitLock = new();
        Lazy<LinearAlgebraProvider<float>> _lap = null!;
        Func<LinearAlgebraProvider<float>> _linearAlgebraProviderFactory = null!;
        bool _disposed;
        readonly ConcurrentDictionary<string, object> _attachedProperties = new();

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="lap">Linear algebra provider to use (optional)</param>
        /// <param name="randomSeed">Initial value of random seed (or null to randomly initialize)</param>
        public BrightDataContext(LinearAlgebraProvider<float>? lap = null, int? randomSeed = null)
        {
            IsStochastic = !randomSeed.HasValue;
            Random = new ThreadSafeRandom(randomSeed);
            _linearAlgebraProviderFactory = () => new LinearAlgebraProvider<float>(this);
            if (lap is not null)
                _lap = new Lazy<LinearAlgebraProvider<float>>(lap);
            else
                _lap = new Lazy<LinearAlgebraProvider<float>>(() => _linearAlgebraProviderFactory());

            Set(Consts.DateTimeCreated, DateTime.UtcNow);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            GC.SuppressFinalize(this);
            Lazy<LinearAlgebraProvider<float>>? oldLap;
            lock (_lapLock) {
                if (_disposed)
                    return;
                _disposed = true;
                oldLap = _lap;
            }
            if (oldLap is not null && oldLap.IsValueCreated)
                oldLap.Value.Dispose();
        }

        void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(BrightDataContext));
        }

        /// <summary>
        /// Default random number generator (thread safe, so it can be shared across multiple threads)
        /// </summary>
        public ThreadSafeRandom Random { get; private set; }

        /// <summary>
        /// Linear algebra provider
        /// </summary>
        public LinearAlgebraProvider<float> LinearAlgebraProvider
        {
            get
            {
                Lazy<LinearAlgebraProvider<float>> lap;
                lock (_lapLock) {
                    ThrowIfDisposed();
                    lap = _lap;
                }
                // Resolve outside the lock: the factory can be slow and may (directly or indirectly)
                // re-enter this property, which would deadlock another thread waiting on _lapLock.
                return lap.Value;
            }
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                Lazy<LinearAlgebraProvider<float>>? oldLap = null;
                lock (_lapLock) {
                    ThrowIfDisposed();
                    if (_lap.IsValueCreated && ReferenceEquals(_lap.Value, value))
                        return;
                    oldLap = _lap;
                    _lap = new Lazy<LinearAlgebraProvider<float>>(value);
                }
                if (oldLap is not null && oldLap.IsValueCreated)
                    oldLap.Value.Dispose();
            }
        }

        /// <summary>
        /// Linear algebra provider factory.
        /// Changing this after the provider has been created has no effect on the current provider.
        /// </summary>
        public Func<LinearAlgebraProvider<float>> LinearAlgebraProviderFactory
        {
            get => _linearAlgebraProviderFactory;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                _linearAlgebraProviderFactory = value;
            }
        }

        /// <summary>
        /// Creates a new temp stream provider
        /// </summary>
        /// <returns></returns>
        public IProvideByteBlocks CreateTempDataBlockProvider()
        {
            ThrowIfDisposed();
            return new TempFileProvider(Get<string>(Consts.BaseTempPath));
        }

        /// <summary>
        /// Returns a typed property from the context
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="name">Property name</param>
        /// <param name="defaultValue">Value to return if the property was not set</param>
        /// <returns></returns>
        public T Get<T>(string name, T defaultValue) where T : notnull
        {
            ThrowIfDisposed();
            if (_attachedProperties.TryGetValue(name, out var obj) && TryGetStoredValue(obj, out T? typed))
                return typed!;
            if (_attachedProperties.ContainsKey(name))
                throw new InvalidCastException($"Property '{name}' is not of type '{typeof(T)}'.");
            return defaultValue;
        }

        static bool TryGetStoredValue<T>(object stored, out T? value)
        {
            if (stored is T typed) {
                value = typed;
                return true;
            }
            value = default;
            return false;
        }

        /// <summary>
        /// Returns a typed property from the context
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="name">Property name</param>
        /// <param name="defaultValueCreator">Callback to return a value if the property was not set</param>
        /// <returns></returns>
        public T Get<T>(string name, Func<T> defaultValueCreator) where T : notnull
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(defaultValueCreator);
            lock (_propertyInitLock) {
                if (_attachedProperties.TryGetValue(name, out var existing) && TryGetStoredValue(existing, out T? stored))
                    return stored!;
                if (_attachedProperties.ContainsKey(name))
                    throw new InvalidCastException($"Property '{name}' is not of type '{typeof(T)}'.");
                // The creator is evaluated under the lock, so it is already exclusive to one caller -
                // there is no need to defer it behind a Lazy. Evaluating before storing also means a
                // throwing creator leaves no entry behind (no cached-exception poisoning) and the store
                // only ever holds plain values, never a mix of values and Lazy wrappers.
                var value = defaultValueCreator()!;
                _attachedProperties[name] = value;
                return value;
            }
        }

        /// <summary>
        /// Returns a typed property from the context (or null if the property was not set)
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="name">Property name</param>
        /// <returns></returns>
        public T? Get<T>(string name) where T : class
        {
            ThrowIfDisposed();
            if (_attachedProperties.TryGetValue(name, out var obj) && TryGetStoredValue(obj, out T? typed))
                return typed;
            if (_attachedProperties.ContainsKey(name))
                throw new InvalidCastException($"Property '{name}' is not of type '{typeof(T)}'.");
            return null;
        }

        /// <summary>
        /// Tries to get a typed property from the context
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="name">Property name</param>
        /// <param name="ret">The property value (if set)</param>
        /// <returns>True if the property was set</returns>
        public bool TryGet<T>(string name, [NotNullWhen(true)]out T? ret)
        {
            ThrowIfDisposed();
            if (_attachedProperties.TryGetValue(name, out var obj) && TryGetStoredValue(obj, out T? typed)) {
                ret = typed!;
                return true;
            }

            ret = default;
            return false;
        }

        /// <summary>
        /// Sets a typed property in this context
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="name">Property name</param>
        /// <param name="value">Property value</param>
        /// <returns></returns>
        public T Set<T>(string name, T value) where T : notnull
        {
            ThrowIfDisposed();
            _attachedProperties[name] = value;
            return value;
        }

        /// <summary>
        /// Removes a typed property from the context
        /// </summary>
        /// <param name="name">Property name</param>
        public void Clear(string name)
        {
            ThrowIfDisposed();
            _attachedProperties.TryRemove(name, out var _);
        }

        /// <summary>
        /// True if the context does not use a predefined random seed
        /// </summary>
        public bool IsStochastic { get; private set; }

        /// <summary>
        /// Resets the random seed
        /// </summary>
        /// <param name="seed">New seed value (or null for a randomly initialized seed)</param>
        public void ResetRandom(int? seed)
        {
            ThrowIfDisposed();
            Random.Reset(seed);
            IsStochastic = !seed.HasValue;
        }

        /// <summary>
        /// Optional interface to provide user notification of long-running operations
        /// </summary>
        public INotifyOperationProgress? UserNotifications { get; set; } = new ConsoleProgressNotification();
    }
}
