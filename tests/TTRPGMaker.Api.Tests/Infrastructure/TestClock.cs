namespace TTRPGMaker.Api.Tests.Infrastructure;

/// <summary>
/// The API's clock in tests: real time plus an offset that tests can move
/// forward (never back), to make notification timers run out. Moving it
/// forward doesn't disturb other tests, since every test has its own users.
/// </summary>
public sealed class TestClock : TimeProvider
{
    private long _offsetTicks;

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + TimeSpan.FromTicks(Interlocked.Read(ref _offsetTicks));

    public void Advance(TimeSpan by) => Interlocked.Add(ref _offsetTicks, by.Ticks);
}
