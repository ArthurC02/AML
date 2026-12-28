using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Services.PublicTextReading.Judgments;

public static class JudgmentSettling
{
    public static readonly TimeSpan WaitedFor = TimeSpan.FromDays(8);

    public const int MostAgain = 3;

    public static (JudgmentProgress Progress, IReadOnlyList<JudgmentId> Again) Of(JudgmentProgress progress, IReadOnlyList<JudgmentStanding> standings, DateTimeOffset now)
    {
        var at = standings.ToDictionary(s => s.Id);
        var unread = progress.Unread.Select(u => at.TryGetValue(u.Id, out var standing) ? Seen(u, standing, now) : u).OfType<UnreadJudgment>().ToList();
        List<JudgmentId> again = [.. unread.Where(u => u.Again < MostAgain && at.TryGetValue(u.Id, out var s) && s.State == JudgmentState.Unread && now - s.Since >= DocumentReceiver.MaxAge)
            .Select(u => u.Id).Distinct().Take(JudgmentCollector.PerPart)];
        return (progress with { Unread = [.. unread.Select(u => again.Contains(u.Id) ? u with { Again = u.Again + 1 } : u)] }, again);
    }

    private static UnreadJudgment? Seen(UnreadJudgment unread, JudgmentStanding at, DateTimeOffset now) => at.State switch
    {
        JudgmentState.Settled => null,
        JudgmentState.Unread => unread with { GivenUp = true },
        _ => unread with { GivenUp = unread.GivenUp || now - at.Since >= WaitedFor },
    };

    public static JudgmentProgress Covered(JudgmentProgress progress, JudgmentScope scope)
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

    private static JudgmentCoverage Joined(JudgmentCoverage? covered, DateOnly day, JudgmentScope scope) =>
        new(covered is not null && covered.Through.AddDays(1) == day ? covered.From : day, day, 0, scope.Kinds, scope.Courts);
}
