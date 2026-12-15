using System.Diagnostics;

namespace Vision.Desktop.Video;

internal enum TakeResult { Item, Timeout, Closed }

/// <summary>
/// A one-slot mailbox between a producer (the camera callback) and one consumer (the processing thread): posting
/// replaces whatever the consumer has not taken yet, and the consumer always receives the newest item the moment it
/// is free. Frames are never queued, so latency stays at one frame, and nothing is lost to "busy" gaps: dropping the
/// frame that arrives while another is in flight (the other common design) throws away a whole frame period each time
/// and halves the output rate as soon as the work per frame is a little longer than the camera's frame period.
/// </summary>
internal sealed class LatestMailbox<T> : IDisposable where T : class
{
    private readonly Lock _lock = new();
    private readonly AutoResetEvent _signal = new(false);
    private T? _item;
    private volatile bool _closed;

    /// <summary>Posts an item. Returns the older, unprocessed item it replaced (so its buffers can be reused), or null.</summary>
    public T? Post(T item)
    {
        T? replaced;
        lock (_lock)
        {
            replaced = _item;
            _item = item;
        }

        _signal.Set();
        return replaced;
    }

    /// <summary>Blocks until an item is available and returns it; returns null once the mailbox is closed.</summary>
    public T? Take()
    {
        while (true)
        {
            _signal.WaitOne();
            if (_closed) return null;

            lock (_lock)
            {
                var item = _item;
                _item = null;
                if (item is not null) return item;
            }
        }
    }

    /// <summary>Like <see cref="Take()"/>, but gives up after <paramref name="timeout"/>.</summary>
    public TakeResult Take(TimeSpan timeout, out T? item)
    {
        var deadline = Stopwatch.GetTimestamp() + (long)(Math.Max(0, timeout.TotalSeconds) * Stopwatch.Frequency);
        while (true)
        {
            lock (_lock)
            {
                if (_item is not null)
                {
                    item = _item;
                    _item = null;
                    return TakeResult.Item;
                }
            }

            item = null;
            if (_closed) return TakeResult.Closed;

            var remaining = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadline);
            if (remaining <= TimeSpan.Zero) return TakeResult.Timeout;

            // A stale signal (its item was taken without waiting) just makes the loop run once more.
            _signal.WaitOne(remaining);
        }
    }

    /// <summary>Wakes the consumer for good; <see cref="Take()"/> returns null from now on.</summary>
    public void Close()
    {
        _closed = true;
        _signal.Set();
    }

    public void Dispose()
    {
        Close();
        _signal.Dispose();
    }
}
