using Aml.Services.Ports;

namespace Aml.Services.PublicTextReading.Stages;

internal sealed class BudgetedCalls(StageLimits limits, TimeProvider clock, StageNoAnswerObserver? noAnswer, CancellationToken ct)
{
    public static readonly TimeSpan MinCall = TimeSpan.FromSeconds(2);

    private TimeSpan _spent;

    public async Task<T?> AnswerAsync<T>(string reader, Func<TimeSpan, Task<T?>> call) where T : class
    {
        var (answer, failure) = await TryAsync(reader, () => SpendAsync(call)).ConfigureAwait(false);
        ReadingTelemetry.StageReaderCalls.Add(1, new("reader", reader), new("outcome", failure ?? "ANSWERED"));
        return answer;
    }

    public async Task<(T? Answer, string? Failure)> TryAsync<T>(string reader, Func<Task<T>> call) where T : class?
    {
        var (started, answer, failure) = (clock.GetTimestamp(), default(T), "no answer");
        try
        {
            answer = await call().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }
#pragma warning disable CA1031
        catch (Exception e) when (e is not OutOfMemoryException && !ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            failure = e.GetType().Name;
        }
        if (answer is not null) return (answer, null);
        noAnswer?.Invoke(reader, failure, clock.GetElapsedTime(started));
        return (null, failure);
    }

    public async Task<T> SpendAsync<T>(Func<TimeSpan, Task<T>> call)
    {
        var limit = NextLimit();
        var started = clock.GetTimestamp();
        try
        {
            return await call(limit).ConfigureAwait(false);
        }
        finally
        {
            _spent += clock.GetElapsedTime(started);
        }
    }

    public TimeSpan NextLimit()
    {
        ct.ThrowIfCancellationRequested();
        var left = limits.Analysis - _spent;
        if (left < MinCall) throw new StageBudgetSpentException();
        return left < limits.Call ? left : limits.Call;
    }
}

public sealed class StageBudgetSpentException() : Exception("The stage reader's budget for this analysis is spent");
