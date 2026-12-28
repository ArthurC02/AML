namespace Aml.Services.Jobs;

public sealed record SourceWait(TimeSpan Most, TimeSpan RetryDelay)
{
    private static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(10);

    public void Validate()
    {
        if (Most <= TimeSpan.Zero) throw new InvalidOperationException("CaseWorkflow:MaxWaitHours must be above zero.");
    }

    public TimeSpan PauseAfter(TimeSpan waited, TimeSpan told = default)
    {
        var pause = Math.Max(Math.Min(waited.Ticks / 2, LongestPause.Ticks), Math.Max(told.Ticks, RetryDelay.Ticks));
        return new(Math.Min(pause, (Most - waited).Ticks));
    }

    public bool GoesOnAfter(TimeSpan waited) => waited < Most;

    public SourceAwaitedException Awaited(TimeSpan waited, string code, TimeSpan told = default) => new(new(code, PauseAfter(waited, told)));
}

public sealed class SourceAwaitedException(JobOutcome.Defer outcome) : Exception(outcome.Code)
{
    public JobOutcome.Defer Outcome { get; } = outcome;
}
