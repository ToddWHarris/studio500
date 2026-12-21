namespace Studio500Emulator.MachineSim;

/// <summary>
/// Preallocated single-producer / single-consumer ring (spec section 7.2). The model writes during
/// Tick under Gate (one producer at a time because Gate is held); the host drains outside Gate.
/// When full, new events are dropped and counted. No allocation after construction.
/// </summary>
public sealed class SimEventRing
{
    private readonly SimEvent[] _buf;
    private long _head; // next write
    private long _tail; // next read
    private long _dropped;

    public SimEventRing(int capacity = 1024)
    {
        if (capacity < 2) throw new ArgumentOutOfRangeException(nameof(capacity));
        _buf = new SimEvent[capacity];
    }

    public int Capacity => _buf.Length;
    public long Dropped => Interlocked.Read(ref _dropped);
    public int Count => (int)(Volatile.Read(ref _head) - Volatile.Read(ref _tail));

    public bool TryWrite(in SimEvent e)
    {
        long head = _head;
        if (head - Volatile.Read(ref _tail) >= _buf.Length) { Interlocked.Increment(ref _dropped); return false; }
        _buf[head % _buf.Length] = e;
        Volatile.Write(ref _head, head + 1);
        return true;
    }

    public bool TryRead(out SimEvent e)
    {
        long tail = _tail;
        if (tail >= Volatile.Read(ref _head)) { e = default; return false; }
        e = _buf[tail % _buf.Length];
        Volatile.Write(ref _tail, tail + 1);
        return true;
    }

    /// <summary>Drop everything (consumer side). Used on load, reset and unload.</summary>
    public void Clear()
    {
        Volatile.Write(ref _tail, Volatile.Read(ref _head));
        Interlocked.Exchange(ref _dropped, 0);
    }
}
