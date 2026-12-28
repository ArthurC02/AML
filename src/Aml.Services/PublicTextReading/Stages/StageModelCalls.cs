using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Aml.Services.Ports;

namespace Aml.Services.PublicTextReading.Stages;

internal sealed class StageModelCalls(IStageReader model, TimeProvider clock, StageNoAnswerObserver? noAnswer, CancellationToken ct)
{
    public static readonly TimeSpan MinCall = TimeSpan.FromSeconds(2);

    private TimeSpan _spent;

    public bool LooksAgain => model.SecondLook is not null;

    public async Task<StageReaderResult> ReadAsync(string text, IReadOnlyList<string> names)
    {
        var (answer, failure) = await TryAsync(model.Name, () => SpendAsync(limit => model.ReadAsync(text, names, limit, ct))).ConfigureAwait(false);
        ReadingTelemetry.StageReaderCalls.Add(1, new("reader", model.Name), new("outcome", failure ?? "ANSWERED"));
        return StageReaderResult.Of(model.Name, answer, text);
    }

    public async Task<StageReaderResult> LookAgainAsync(SecondLookRequest request)
    {
        var (embedding, readAsync) = model.SecondLook!;
        var (result, _) = await TryAsync(StageReaderNames.SecondLook, () => SecondLook.ReadAsync(request, Embed, Ask)).ConfigureAwait(false);
        return result ?? SecondLook.Unanswered;

        IReadOnlyList<float[]> Embed(IReadOnlyList<string> inputs)
        {
            _ = NextLimit();
            return embedding.Embed(inputs, ct);
        }

        Task<SecondLookReply?> Ask(SecondLookQuestion question) => SpendAsync(limit => readAsync(question, limit, ct));
    }

    private async Task<(T? Answer, string? Failure)> TryAsync<T>(string reader, Func<Task<T>> call) where T : class?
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

    private async Task<T> SpendAsync<T>(Func<TimeSpan, Task<T>> call)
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

    private TimeSpan NextLimit()
    {
        ct.ThrowIfCancellationRequested();
        var left = model.Limits.Analysis - _spent;
        if (left < MinCall) throw new StageBudgetSpentException();
        return left < model.Limits.Call ? left : model.Limits.Call;
    }
}

public sealed class StageBudgetSpentException() : Exception("The stage reader's budget for this analysis is spent");
