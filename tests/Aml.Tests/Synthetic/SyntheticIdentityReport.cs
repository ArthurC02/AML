using System.Globalization;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Synthetic;

public static partial class SyntheticReport
{
    private static readonly string[] DataCarriedLevels = ["0", "1", "2+"];

    private static IEnumerable<string> IdentityByGroup(List<PairOutcome> alerts) =>
    [
        "\nIdentity: product decision and evidence score (sum by truth)",
        .. Identity("all", alerts),
        .. Enum.GetValues<RecordKind>().SelectMany(k => Identity(k.ToString(), [.. alerts.Where(x => x.Truth.Kind == k)])),
        .. DataCarriedLevels.SelectMany(d =>Identity("data carried " + d, [.. alerts.Where(x => x.DataCarried == d)])),
    ];

    private static string[] Identity(string label, List<PairOutcome> x)
    {
        int Id(IdentityDecision d, bool? same = null) => Decided(x, d, same);
        string Median(bool same) => x.Where(p => p.Truth.SamePerson == same).Select(p => p.Score!.Total).Order().ToList() is { Count: > 0 } s
            ? s[s.Count / 2].ToString(CultureInfo.InvariantCulture) : "n/a";
        return x.Count == 0 ? [] :
        [
            $"| {label} | {x.Count} | product: decided {Pct(Id(IdentityDecision.Match) + Id(IdentityDecision.NoMatch), x.Count)}, MATCH right {Pct(Id(IdentityDecision.Match, true), Id(IdentityDecision.Match))}, NO_MATCH right {Pct(Id(IdentityDecision.NoMatch, false), Id(IdentityDecision.NoMatch))}, PROBABLE {Id(IdentityDecision.ProbableMatch)} (same {Id(IdentityDecision.ProbableMatch, true)}), REVIEW {Id(IdentityDecision.Review)} "
                + $"| evidence score median: same person {Median(true)}, another person {Median(false)} |",
        ];
    }

    private static string[] IdentityItems(List<PairOutcome> alerts) =>
    [
        "\nWrong automatic identity decisions by kind (items, applied)",
        .. alerts.Where(x => x.Alert!.Identity.Decision == (x.Truth.SamePerson ? IdentityDecision.NoMatch : IdentityDecision.Match))
            .GroupBy(x => $"product {x.Alert!.Identity.Decision} {x.Truth.Kind}: {Items(x.Score!)}").Select(Counted),
        "\nPROBABLE_MATCH for another person (items)",
        .. alerts.Where(x => !x.Truth.SamePerson && x.Alert!.Identity.Decision == IdentityDecision.ProbableMatch)
            .GroupBy(x => $"stage 3 row {x.Alert!.Identity.Stage3Row} {x.Truth.Kind}: {Items(x.Score!)} [{string.Join(",", x.Truth.Tags)}]").Select(Counted),
    ];

    private static string[] IdentityByKind(List<PairOutcome> alerts) =>
    [
        "\nReview priority of another person's pair (stage 3)",
        .. alerts.Where(x => !x.Truth.SamePerson).GroupBy(x => x.Truth.Kind).OrderBy(g => g.Key)
            .Select(g => $"| {g.Key} | {Tally(g.Select(x => x.Alert!.ReviewPriority?.ToString() ?? x.Alert!.PairResult.ToString()))} |"),
        "\nSame person: stage 3 decision by kind",
        .. alerts.Where(x => x.Truth.SamePerson).GroupBy(x => x.Truth.Kind).OrderBy(g => g.Key).Select(g => $"| {g.Key} | {Decisions(g)} |"),
        "\nVariations of the same person: count, stage 3 decision",
        .. alerts.Where(x => x.Truth.SamePerson).SelectMany(x => x.Truth.Tags.Where(IsVariation).Select(t => (t, x)))
            .GroupBy(x => x.t, x => x.x).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"| {g.Key} | {g.Count()} | {Decisions(g)} |"),
    ];

    private static bool IsVariation(string tag) =>
        tag.StartsWith("name:", StringComparison.Ordinal) || tag.StartsWith("dob:", StringComparison.Ordinal) || tag.StartsWith("document:", StringComparison.Ordinal);

    private static string Decisions(IEnumerable<PairOutcome> pairs) =>
        string.Join(", ", pairs.GroupBy(x => x.Alert!.Identity.Decision).OrderBy(d => d.Key).Select(d => $"{d.Key} {d.Count()}"));

    private static string[] BirthDates(List<PairOutcome> alerts)
    {
        var strangers = alerts.Where(x => !x.Truth.SamePerson && x.Case.Subject.Dob is not null && x.Truth.Fields.Dobs.Count > 0).ToList();
        return
        [
            "\nBirth-date tolerance (2 years): pairs by truth and DOB evidence; product decision",
            .. alerts.Where(x => x.Alert!.Identity.Evidence[EvidenceGroup.DateOfBirth] is { Status: not (ComparisonStatus.SubjectMissing or ComparisonStatus.ProfileMissing) })
                .GroupBy(x => $"{(x.Truth.SamePerson ? "same" : "other")}{(x.Truth.Tags.Contains("dob:typo") ? " (one-day typo)" : "")}: {DobKind(x)}").OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => $"| {g.Key} | {g.Count()} | {Tally(g.Select(x => x.Alert!.Identity.Decision.ToString()))} |"),
            $"| strangers with a DOB on both sides | {strangers.Count}; within two years (truth) {strangers.Count(x => x.Truth.Fields.Dobs.Any(d => !x.Case.Subject.Dob!.Value.IsMoreThanYearsApart(d, EvidenceBuilder.DobToleranceYears)))} |",
        ];
    }

    private static string DobKind(PairOutcome x) => x.Alert!.Identity.Evidence[EvidenceGroup.DateOfBirth] switch
    {
        { Status: ComparisonStatus.Conflict } e => e.Detail!,
        { Detail: ReasonCodes.DobAgreesWithinTolerance } => "within tolerance",
        { IsSupport: true } e => $"agrees {e.Strength}",
        var e => $"{e.Status} {e.Detail}",
    };

    private static string Tally(IEnumerable<string> xs) => string.Join(", ", xs.GroupBy(x => x).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}"));

    private static string Items(IdentityScore s)
    {
        var items = s.Items.Where(i => i.Code is not null).Select(i => $"{i.Code} {i.Points.ToString(CultureInfo.InvariantCulture)}").DefaultIfEmpty("no item");
        return string.Join(" + ", items) + (s.Applied.Count > 0 ? $" [{string.Join(",", s.Applied)}]" : "");
    }
}
