using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IJudgmentCoverage
{
    /// <summary>Null: no day's judgments have all been read.</summary>
    Task<JudgmentCoverage?> GetAsync(CancellationToken ct);
}

public interface IJudgmentProgress
{
    Task<(JudgmentProgress? Progress, long Version)> ReadAsync(CancellationToken ct);

    /// <summary>The new version, or null (nothing written) when another run has written since <paramref name="over"/>.</summary>
    Task<long?> WriteAsync(JudgmentProgress progress, long over, CancellationToken ct);
}

/// <param name="Day">The day begun and not completed, its ids submitted up to and including <paramref name="After"/> in ordinal order.</param>
public sealed record JudgmentProgress(string Scope, JudgmentCoverage? Covered = null, DateOnly? Day = null, string? After = null)
{
    /// <summary>The days submitted whole and not covered yet, in order.</summary>
    public IReadOnlyList<DateOnly> Submitted { get; init; } = [];

    public IReadOnlyList<UnreadJudgment> Unread { get; init; } = [];

    /// <summary>The days asked for that no answer has listed, nor any later one: not known to be built yet.</summary>
    public IReadOnlyList<DateOnly> Unlisted { get; init; } = [];

    public IReadOnlyList<UnparsedIds> Unparsed { get; init; } = [];
}

public sealed record UnparsedIds(DateOnly Day, int Count);

/// <param name="GivenUp">Its reading ended without one, and its day waits for it no longer.</param>
public sealed record UnreadJudgment(JudgmentId Id, DateOnly Day, bool GivenUp = false, int Again = 0);
