using System.Globalization;
using System.Text;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Synthetic;

public static partial class SyntheticReport
{
    private static readonly (string Label, RecordKind[] Kinds)[] RecordGroups =
    [
        ("list records", [RecordKind.Sanction, RecordKind.Pep, RecordKind.Rca, RecordKind.WantedList]),
        ("adverse records", [RecordKind.News, RecordKind.PressRelease, RecordKind.CourtRuling]),
    ];

    public static string Pct(int n, int d) => d == 0 ? "n/a" : string.Create(CultureInfo.InvariantCulture, $"{100.0 * n / d:0.0}% ({n}/{d})");

    public static string Write(IReadOnlyList<SyntheticCase> cases, IReadOnlyList<PairOutcome> o, IReadOnlyList<ExternalFixture> external)
    {
        var alerts = o.Where(x => x.Alert is not null).ToList();
        IEnumerable<string> lines =
        [
            .. Truths(cases, o), .. ChainStages(cases, o, alerts), .. EndResults(o), .. Extraction(o), .. StatedInText(alerts), .. LegalStages(alerts),
            .. IdentityByGroup(alerts), .. IdentityItems(alerts), .. IdentityByKind(alerts), .. BirthDates(alerts), .. ExternalPages(external),
        ];
        return new StringBuilder().AppendJoin("", lines.Select(l => l + "\n")).ToString();
    }

    private static IEnumerable<string> Truths(IReadOnlyList<SyntheticCase> cases, IReadOnlyList<PairOutcome> o)
    {
        int N(RecordKind k, bool same, bool holds) => o.Count(x => x.Truth.Kind == k && x.Truth.SamePerson == same && x.Truth.ConditionHolds == holds);
        yield return $"Cases {cases.Count} (HTML {cases.Count(c => c.Html)}), candidates {o.Count}";
        yield return "| kind | same, holds | same, not | other, holds | other, not |";
        foreach (var k in Enum.GetValues<RecordKind>()) yield return $"| {k} | {N(k, true, true)} | {N(k, true, false)} | {N(k, false, true)} | {N(k, false, false)} |";
        foreach (var (label, kinds) in RecordGroups)
        {
            var q = SyntheticMeasure.Quality(cases, SyntheticAssumptions.Default.AsOf, kinds);
            yield return string.Create(CultureInfo.InvariantCulture, $"Comparison cells, {label}: missing {q.MissingRate:P0}, ambiguous {q.UncertainRate:P0}, conflict {q.ConflictRate:P0} ({q.ComparisonCells} cells)");
        }
    }

    private static string[] ChainStages(IReadOnlyList<SyntheticCase> cases, IReadOnlyList<PairOutcome> o, List<PairOutcome> alerts)
    {
        var staged = alerts.Where(x => x.StageRight is not null).ToList();
        var notIngested = o.Where(x => x.Loss.StartsWith("extraction: Case not ingested", StringComparison.Ordinal)).Select(x => x.Case.Id).Distinct().Count();
        int Id(IdentityDecision d, bool? same = null) => Decided(alerts, d, same);
        return
        [
            "\nChain stages (product identity policy)",
            $"| ingest | {Pct(cases.Count - notIngested, cases.Count)} Cases read |",
            $"| fields | {Pct(o.Count(x => x.FieldErrors.Count == 0), o.Count)} candidates with every checked field right |",
            $"| candidate | {Pct(alerts.Count(x => !x.FieldErrors.Contains("candidate:rows-not-folded")), o.Count)} found, rows folded into one alert |",
            $"| condition | {Pct(alerts.Count(x => x.ConditionRight), alerts.Count)} list type and status right; undecided {alerts.Count(x => !x.ConditionRight && Status(x) == ConditionStatus.Unknown)}, wrong {alerts.Count(x => !x.ConditionRight && Status(x) != ConditionStatus.Unknown)} |",
            $"| legal stage | {Pct(staged.Count(x => x.StageRight == true), staged.Count)} right |",
            $"| identity | MATCH {Id(IdentityDecision.Match)} (same person {Id(IdentityDecision.Match, true)}), NO_MATCH {Id(IdentityDecision.NoMatch)} (different person {Id(IdentityDecision.NoMatch, false)}), PROBABLE_MATCH {Id(IdentityDecision.ProbableMatch)} (same person {Id(IdentityDecision.ProbableMatch, true)}), REVIEW {Id(IdentityDecision.Review)} |",
            $"| pair result | right automatic {Right(o)}, wrong automatic {o.Count(x => x.Loss.StartsWith("WRONG", StringComparison.Ordinal))}, REVIEW {o.Count(x => x.Alert?.PairResult == ScreeningAssessment.Review)} |",
        ];
    }

    private static string[] EndResults(IReadOnlyList<PairOutcome> o)
    {
        var automatic = o.Count(x => SyntheticMeasure.IsAutomatic(x.Alert?.PairResult));
        return
        [
            "\nEnd results",
            "| measure | product |",
            $"| decided (no reviewer) | {Pct(automatic, o.Count)} |",
            $"| right of those | {Pct(Right(o), automatic)} |",
            .. new[] { ScreeningAssessment.Hit, ScreeningAssessment.NoHit, ScreeningAssessment.NotApplicable }
                .Select(r => $"| automatic {r} precision | {Pct(o.Count(x => x.Alert?.PairResult == r && x.Truth.Expected == r), o.Count(x => x.Alert?.PairResult == r))} |"),
            "\nWhere each end result was lost (product)",
            .. o.GroupBy(x => x.Loss).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(Counted),
        ];
    }

    private static string[] Extraction(IReadOnlyList<PairOutcome> o) =>
    [
        "\nExtraction errors",
        .. o.SelectMany(x => x.FieldErrors.Select(e => (e, x.Case.Html))).GroupBy(x => $"{x.e} ({(x.Html ? "html" : "txt")})").OrderBy(g => g.Key, StringComparer.Ordinal).Select(Counted),
    ];

    private static IEnumerable<string> StatedInText(List<PairOutcome> alerts) =>
    [
        "\nStated next to the name in the attached text: read by the identity checks",
        Stated(alerts, "text:age", withGender: true), Stated(alerts, "text:age", withGender: false),
        Stated(alerts, "text:birth-date", withGender: true), Stated(alerts, "text:birth-date", withGender: false),
        Stated(alerts, "text:gender", withGender: true),
    ];

    private static string Stated(List<PairOutcome> alerts, string tag, bool withGender)
    {
        var group = tag switch { "text:age" => EvidenceGroup.StatedAge, "text:birth-date" => EvidenceGroup.StatedBirthDate, _ => EvidenceGroup.StatedGender };
        var stated = alerts.Where(x => x.Truth.Tags.Contains(tag) && x.Truth.Tags.Contains("text:gender") == withGender && !x.Truth.Tags.Contains("text:masked-name")).ToList();
        var beside = (tag, withGender) switch { ("text:gender", _) => "", (_, true) => " with gender", _ => " alone" };
        return $"| {tag}{beside} | {Pct(stated.Count(x => x.Alert!.Identity.Evidence.ContainsKey(group)), stated.Count)} |";
    }

    private static string[] LegalStages(List<PairOutcome> alerts) =>
    [
        "\nLegal stage: truth -> read (rules)",
        .. alerts.Where(x => x.StageRight is not null)
            .GroupBy(x => $"{x.Truth.Kind}{(x.Truth.Tags.Contains("text:judgment") ? " judgment" : "")} {x.Truth.Stage} -> {Stage(x)}{(x.Truth.Tags.FirstOrDefault(t => t.StartsWith("text:other", StringComparison.Ordinal)) is { } m ? " [" + m + "]" : "")}{(x.Truth.Tags.Contains("text:masked-name") ? " [masked]" : "")}")
            .OrderBy(g => g.Key, StringComparer.Ordinal).Select(Counted),
    ];

    private static IEnumerable<string> ExternalPages(IReadOnlyList<ExternalFixture> external)
    {
        IEnumerable<string> Of(bool received) => external.Where(x => (x.Scenario == "RECEIVED_URL") == received).GroupBy(x => x.Scenario)
            .Select(g => $"| {g.Key} | {g.Count()} documents, {g.Sum(x => x.Persons.Count)} persons, customer named in {g.Count(x => x.Persons.Any(p => p.IsCustomer))} |");
        return ["\nReceived pages (run: SyntheticPageTests, SyntheticPageCaseTests)", .. Of(true), "\nGenerated, not run (path not built)", .. Of(false)];
    }

    private static string Counted<T>(IGrouping<string, T> g) => $"| {g.Key} | {g.Count()} |";

    private static int Right(IReadOnlyList<PairOutcome> o) => o.Count(x => x.Loss.StartsWith("right", StringComparison.Ordinal));

    private static int Decided(IReadOnlyList<PairOutcome> x, IdentityDecision d, bool? same) => x.Count(p => p.Alert!.Identity.Decision == d && (same is null || p.Truth.SamePerson == same));

    private static ConditionStatus? Status(PairOutcome x) => x.Alert!.Conditions.FirstOrDefault(c => c.Type == x.Truth.ListType)?.Status;

    private static string Stage(PairOutcome x) => x.Alert!.Conditions.FirstOrDefault(c => c.Type == x.Truth.ListType)?.LegalStage.ToString() ?? "-";
}
