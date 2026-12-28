using System.Collections.Concurrent;
using Aml.Core.PublicTextReading.Stages;
using Aml.Services.Ports;

namespace Aml.Tests;

public sealed record StageCall(string Text, IReadOnlyList<string> Names, TimeSpan Timeout, CancellationToken Token);

public sealed class FakeStageReader(string name, Func<StageCall, Task<StageAnswer?>> answer) : IStageReader
{
    public FakeStageReader(string name, Func<string, StageAnswer?> answer) : this(name, call => Task.FromResult(answer(call.Text))) { }

    public FakeStageReader(string name, LegalStage? stage) : this(name, _ => stage is { } s ? new StageAnswer(s) : null) { }

    public static FakeStageReader Llm(Func<StageCall, Task<StageAnswer?>> answer, StageSecondLook? secondLook = null) =>
        new(StageReaderNames.LanguageModel, answer) { Limits = LlmLimits, SecondLook = secondLook };

    public static StageLimits LlmLimits { get; } = new(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90));

    public string Name => name;

    public string? Version { get; init; }

    public StageLimits Limits { get; init; } = StageLimits.None;

    public StageSecondLook? SecondLook { get; init; }

    public ConcurrentQueue<StageCall> Calls { get; } = [];

    public Task<StageAnswer?> ReadAsync(string text, IReadOnlyList<string> names, TimeSpan timeout, CancellationToken ct)
    {
        var call = new StageCall(text, names, timeout, ct);
        Calls.Enqueue(call);
        return answer(call);
    }
}
