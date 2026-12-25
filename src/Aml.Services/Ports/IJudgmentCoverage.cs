using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IJudgmentCoverage
{
    Task<JudgmentCoverage?> GetAsync(CancellationToken ct);
}

public interface IJudgmentProgress
{
    Task<(JudgmentProgress? Progress, long Version)> ReadAsync(CancellationToken ct);

    Task<long?> WriteAsync(JudgmentProgress progress, long over, CancellationToken ct);
}

public sealed record JudgmentProgress(string Scope, JudgmentCoverage? Covered = null, DateOnly? Day = null, string? After = null)
{
    public IReadOnlyList<DateOnly> Submitted { get; init; } = [];

    public IReadOnlyList<UnreadJudgment> Unread { get; init; } = [];

    public IReadOnlyList<DateOnly> Unlisted { get; init; } = [];

    public IReadOnlyList<UnparsedIds> Unparsed { get; init; } = [];
}

public sealed record UnparsedIds(DateOnly Day, int Count);

public sealed record UnreadJudgment(JudgmentId Id, DateOnly Day, bool GivenUp = false, int Again = 0);
