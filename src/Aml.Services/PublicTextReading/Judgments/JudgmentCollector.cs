using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Services.PublicTextReading.Judgments;

public sealed record CollectedDay(DateOnly Day, int Listed, int Unreadable, int InScope, int Submitted, int Pending, bool Completed);

public sealed record JudgmentRun(IReadOnlyList<CollectedDay> Days, JudgmentCoverage? Coverage, int Waiting, string? Problem = null);

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: source, documents, progress, scope and clock")]
public sealed class JudgmentCollector(IJudgmentDocuments documents, IJudgmentProgress progress, JudgmentScope scope, TimeProvider clock, IPublicJudgments? source = null)
{
    public static readonly TimeSpan Budget = TimeSpan.FromMinutes(4);

    public const int PerPart = 200;

    private sealed record Kept(JudgmentProgress At, long Version);

    public async Task<JudgmentRun> CollectAsync(CancellationToken ct)
    {
        if (source is null) return new([], null, 0, JudgmentProblems.NotConfigured);
        var until = clock.GetUtcNow() + Budget;
        var (stored, version) = await progress.ReadAsync(ct).ConfigureAwait(false);
        var kept = new Kept(stored?.Scope == scope.ToString() ? stored : new JudgmentProgress(scope.ToString()), version);
        var changes = await source.ChangedAsync(ct).ConfigureAwait(false);
        var days = new List<CollectedDay>();
        Kept? now = kept;
        if (changes.AskedFor is { } asked && changes.Days.All(d => d.Day != asked) && !kept.At.Unlisted.Contains(asked))
            now = await KeepAsync(kept.At with { Unlisted = [.. kept.At.Unlisted, asked] }, version, ct).ConfigureAwait(false);
        foreach (var day in Due(changes.Days, now?.At ?? kept.At).TakeWhile(_ => days.All(d => d.Completed) && now is not null))
        {
            var (collected, after) = await CollectAsync(day, now!, until, ct).ConfigureAwait(false);
            days.Add(collected);
            now = after;
        }
        if (now is not null) now = await SettleAsync(now, until, ct).ConfigureAwait(false);
        var at = now?.At ?? (await progress.ReadAsync(ct).ConfigureAwait(false)).Progress;
        return new(days, at?.Covered, at?.Unread.Count(u => !u.GivenUp) ?? 0, now is null ? null : WhyStopped(changes, until));
    }

    private string? WhyStopped(JudgmentChanges changes, DateTimeOffset until) => clock.GetUtcNow() < until ? changes.Problem : JobOutcome.Timeout;

    private static IOrderedEnumerable<ChangedDay> Due(IReadOnlyList<ChangedDay> listed, JudgmentProgress at)
    {
        var last = at.Submitted.Count > 0 ? at.Submitted[^1] : at.Covered?.Through;
        var unchanged = at.Unlisted.Where(day => listed.All(d => d.Day != day) && listed.Any(d => d.Day > day)).Select(day => new ChangedDay(day, default, []));
        return listed.Concat(unchanged).Where(d => !(d.Day <= last)).OrderBy(d => d.Day);
    }

    private async Task<(CollectedDay, Kept?)> CollectAsync(ChangedDay day, Kept from, DateTimeOffset until, CancellationToken ct)
    {
        var read = day.Ids.Select(text => JudgmentId.TryParse(text, out var id) ? id : null).ToList();
        var inScope = read.OfType<JudgmentId>().Where(scope.Covers).Distinct().OrderBy(id => id.Value, StringComparer.Ordinal).ToList();
        var after = from.At.Day == day.Day ? from.At.After : null;
        var parts = inScope.Where(id => after is null || string.CompareOrdinal(id.Value, after) > 0).Chunk(PerPart).ToList();
        var (kept, submitted, pending, done) = (from, 0, 0, 0);
        for (; done < parts.Count && kept is not null && clock.GetUtcNow() < until; done++)
        {
            var part = parts[done];
            pending += await documents.QueueAsync([.. part.Select(Request)], day.EndsAt, ct).ConfigureAwait(false);
            submitted += part.Length;
            kept = await KeepAsync(kept.At with { Day = day.Day, After = part[^1].Value, Unread = [.. kept.At.Unread, .. part.Select(id => new UnreadJudgment(id, day.Day))] }, kept.Version, ct)
                .ConfigureAwait(false);
        }
        var completed = kept is not null && done == parts.Count;
        var unparsed = read.Count(id => id is null);
        if (completed) kept = await KeepAsync(Whole(kept!.At, day.Day, unparsed), kept.Version, ct).ConfigureAwait(false);
        return (new(day.Day, day.Ids.Count, unparsed, inScope.Count, submitted, pending, completed), kept);
    }

    private static JudgmentProgress Whole(JudgmentProgress at, DateOnly day, int unparsed) => at with
    {
        Submitted = [.. at.Submitted, day],
        Day = null,
        After = null,
        Unlisted = [.. at.Unlisted.Where(d => d > day)],
        Unparsed = unparsed == 0 ? at.Unparsed : [.. at.Unparsed, new(day, unparsed)],
    };

    private async Task<Kept?> SettleAsync(Kept from, DateTimeOffset until, CancellationToken ct)
    {
        if (from.At is { Submitted.Count: 0, Unread.Count: 0 }) return from;
        var standings = new List<JudgmentStanding>();
        foreach (var part in from.At.Unread.OrderBy(u => u.GivenUp).Select(u => u.Id).Distinct().Chunk(PerPart).TakeWhile(_ => clock.GetUtcNow() < until))
            standings.AddRange(await documents.StandingAsync(part, ct).ConfigureAwait(false));
        var (settled, again) = JudgmentSettling.Of(from.At, standings, clock.GetUtcNow());
        var kept = await KeepAsync(JudgmentSettling.Covered(settled, scope), from.Version, ct).ConfigureAwait(false);
        if (kept is not null && again.Count > 0) await documents.QueueAsync([.. again.Select(Request)], clock.GetUtcNow(), ct).ConfigureAwait(false);
        return kept;
    }

    private async Task<Kept?> KeepAsync(JudgmentProgress now, long over, CancellationToken ct) =>
        await progress.WriteAsync(now, over, ct).ConfigureAwait(false) is { } version ? new(now, version) : null;

    private JudgmentRequest Request(JudgmentId id)
    {
        var document = new DocumentReceipt(DocumentKeys.IdOf(id), source!.AddressOf(id), DocumentStatus.Pending, clock.GetUtcNow());
        return new(id, document, PageFetcher.Job(document));
    }
}
