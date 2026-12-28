using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;

namespace Aml.Services.Ports;

public interface IStageReader
{
    string Name { get; }

    string? Version => null;

    StageLimits Limits => StageLimits.None;

    StageSecondLook? SecondLook => null;

    Task<StageAnswer?> ReadAsync(string text, IReadOnlyList<string> names, TimeSpan timeout, CancellationToken ct);
}

public sealed record StageLimits(TimeSpan Call, TimeSpan Analysis)
{
    public static readonly StageLimits None = new(TimeSpan.MaxValue, TimeSpan.MaxValue);
}

public sealed record StageSecondLook(IStageEmbedding Embedding, Func<SecondLookQuestion, TimeSpan, CancellationToken, Task<SecondLookReply?>> ReadAsync, string? Version = null);

public interface IStageEmbedding
{
    IReadOnlyList<float[]> Embed(IReadOnlyList<string> inputs, CancellationToken ct);
}
