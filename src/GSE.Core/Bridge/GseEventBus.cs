using System.Collections.Concurrent;

namespace GSE.Core.Bridge;

public sealed class GseEventBus : IGseEventBus
{
    private readonly ConcurrentDictionary<Type, HandlerBucket> _buckets = new();

    public IDisposable Subscribe<TEvent>(Action<TEvent> handler) where TEvent : IGseEvent
    {
        ArgumentNullException.ThrowIfNull(handler);
        var bucket = _buckets.GetOrAdd(typeof(TEvent), static _ => new HandlerBucket());
        bucket.Add(handler);
        return new Subscription(bucket, handler);
    }

    public void Publish<TEvent>(TEvent evt) where TEvent : IGseEvent
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (!_buckets.TryGetValue(typeof(TEvent), out var bucket))
            return;

        var snapshot = bucket.Snapshot();
        for (int i = 0; i < snapshot.Length; i++)
        {
            if (snapshot[i] is Action<TEvent> typedHandler)
            {
                typedHandler(evt);
            }
        }
    }

    private sealed class HandlerBucket
    {
        private readonly object _gate = new();
        private readonly List<Delegate> _handlers = new();

        public void Add(Delegate handler)
        {
            lock (_gate)
            {
                _handlers.Add(handler);
            }
        }

        public void Remove(Delegate handler)
        {
            lock (_gate)
            {
                _handlers.Remove(handler);
            }
        }

        public Delegate[] Snapshot()
        {
            lock (_gate)
            {
                return _handlers.Count == 0 ? Array.Empty<Delegate>() : _handlers.ToArray();
            }
        }
    }

    private sealed class Subscription : IDisposable
    {
        private readonly HandlerBucket _bucket;
        private Delegate? _handler;

        public Subscription(HandlerBucket bucket, Delegate handler)
        {
            _bucket = bucket;
            _handler = handler;
        }

        public void Dispose()
        {
            var h = Interlocked.Exchange(ref _handler, null);
            if (h is not null)
            {
                _bucket.Remove(h);
            }
        }
    }
}
