namespace Studio500Emulator.Tests;

public sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private long _ts;

    public override DateTimeOffset GetUtcNow() => _now;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _ts;

    public void Advance(TimeSpan t)
    {
        _now += t;
        _ts += (long)(t.TotalSeconds * TimestampFrequency);
    }
}
