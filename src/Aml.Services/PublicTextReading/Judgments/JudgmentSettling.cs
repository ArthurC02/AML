using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Services.PublicTextReading.Judgments;

/// <summary>When a day submitted counts as covered, and what becomes of a judgment given up (external-sources.md#court-judgments-source-1).</summary>
public static class JudgmentSettling
{
    /// <summary>Above the week after which a judgment waiting for its source fails, so only work that never ends is given up by it.</summary>
    public static readonly TimeSpan WaitedFor = TimeSpan.FromDays(8);

    public const int MostAgain = 3;

    public static JudgmentProgress Of(JudgmentProgress progress, IReadOnlyList<JudgmentStanding> standings, JudgmentScope scope, DateTimeOffset now, int mostNow, out IReadOnlyList<JudgmentId> again)
    {
        var at = standings.ToDictionary(s => s.Id);
        var unread = progress.Unread.Select(u => at.TryGetValue(u.Id, out var standing) ? Seen(u, standing, now) : u).OfType<UnreadJudgment>().ToList();
        var due = again = [.. unread.Where(u => u.Again < MostAgain && at.TryGetValue(u.Id, out var s) && s.State == JudgmentState.Unread && now - s.Since >= PageReceiver.MaxAge)
            .Select(u => u.Id).Distinct().Take(mostNow)];
        return Covered(progress with { Unread = [.. unread.Select(u => due.Contains(u.Id) ? u with { Again = u.Again + 1 } : u)] }, scope);
    }

    private static UnreadJudgment? Seen(UnreadJudgment unread, JudgmentStanding at, DateTimeOffset now) => at.State switch
    {
        JudgmentState.Settled => null,
        JudgmentState.Unread => unread with { GivenUp = true },
        _ => unread with { GivenUp = unread.GivenUp || now - at.Since >= WaitedFor },
    };

    private static JudgmentProgress Covered(JudgmentProgress progress, JudgmentScope scope)
    {
        var settled = progress.Submitted.TakeWhile(day => !progress.Unread.Any(u => u.Day == day && !u.GivenUp)).ToList();
        if (settled.Aggregate(progress.Covered, (covered, day) => Joined(covered, day, scope)) is not { } covered) return progress;
        bool Within(DateOnly day) => day >= covered.From && day <= covered.Through;
        return progress with
        {
            Covered = covered with { NotRead = progress.Unread.Where(u => Within(u.Day)).DistinctBy(u => u.Id).Count() + progress.Unparsed.Where(u => Within(u.Day)).Sum(u => u.Count) },
            Submitted = [.. progress.Submitted.Skip(settled.Count)],
            Unread = [.. progress.Unread.Where(u => u.Again < MostAgain || u.Day >= covered.From)],
            Unparsed = [.. progress.Unparsed.Where(u => u.Day >= covered.From)],
        };
    }

    // A day missed can no longer be asked for: what is covered begins again after it.
    private static JudgmentCoverage Joined(JudgmentCoverage? covered, DateOnly day, JudgmentScope scope) =>
        new(covered is not null && covered.Through.AddDays(1) == day ? covered.From : day, day, 0, scope.Kinds, scope.Courts);
}
