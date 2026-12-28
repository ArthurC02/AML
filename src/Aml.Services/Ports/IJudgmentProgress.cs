using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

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

    public IOrderedEnumerable<ChangedDay> Due(IReadOnlyList<ChangedDay> listed)
    {
        var last = Submitted.Count > 0 ? Submitted[^1] : Covered?.Through;
        var unchanged = Unlisted.Where(day => listed.All(d => d.Day != day) && listed.Any(d => d.Day > day)).Select(day => new ChangedDay(day, default, []));
        return listed.Concat(unchanged).Where(d => !(d.Day <= last)).OrderBy(d => d.Day);
    }

    public JudgmentProgress WithPart(DateOnly day, IReadOnlyList<JudgmentId> part) =>
        this with { Day = day, After = part[^1].Value, Unread = [.. Unread, .. part.Select(id => new UnreadJudgment(id, day))] };

    public JudgmentProgress WithWhole(DateOnly day, int unparsed) => this with
    {
        Submitted = [.. Submitted, day],
        Day = null,
        After = null,
        Unlisted = [.. Unlisted.Where(d => d > day)],
        Unparsed = unparsed == 0 ? Unparsed : [.. Unparsed, new(day, unparsed)],
    };
}

public sealed record UnparsedIds(DateOnly Day, int Count);

public sealed record UnreadJudgment(JudgmentId Id, DateOnly Day, bool GivenUp = false, int Again = 0);
