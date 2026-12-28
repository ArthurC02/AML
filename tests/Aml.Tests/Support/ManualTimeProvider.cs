namespace Aml.Tests;

public sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() { using var held = Hold(); return _now; }
    public override long GetTimestamp() => GetUtcNow().UtcTicks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public int TimersPending { get { using var held = Hold(); return _timers.Count; } }

    public bool FiresWithin(TimeSpan span) { using var held = Hold(); return _timers.Any(t => t.Due <= _now + span); }

    public void Advance(TimeSpan by)
    {
        foreach (var t in Due(by)) t.Fire();
    }

    public async Task<T> PassUntilAsync<T>(Task<T> running, int seconds = 1)
    {
        while (!running.IsCompleted)
        {
            if (FiresWithin(TimeSpan.FromSeconds(seconds))) Advance(TimeSpan.FromSeconds(1));
            await Task.Yield();
        }
        return await running;
    }

    private List<ManualTimer> Due(TimeSpan by)
    {
        using var held = Hold();
        _now += by;
        List<ManualTimer> due = [.. _timers.Where(t => t.Due <= _now)];
        _timers.RemoveAll(due.Contains);
        return due;
    }

    private static Held Hold()
    {
        Gate.Wait();
        return new Held(Gate);
    }

    private readonly struct Held(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    private sealed class ManualTimer(ManualTimeProvider clock, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset Due { get; private set; }

        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (!Schedule(dueTime)) return true;
            if (dueTime <= TimeSpan.Zero) clock.Advance(TimeSpan.Zero);
            return true;
        }

        private bool Schedule(TimeSpan dueTime)
        {
            using var held = Hold();
            clock._timers.Remove(this);
            if (dueTime == Timeout.InfiniteTimeSpan) return false;
            Due = clock._now + dueTime;
            clock._timers.Add(this);
            return true;
        }

        public void Dispose() => Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
