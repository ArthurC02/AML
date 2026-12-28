using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private static readonly string[] Lists = ["Sanction", "PEP", "RCA", "News", "Court", "Election", "overall"];
    private enum Verdict { NoHit, Review, Hit }
    private sealed record Source(string List, ConditionStatus Truth, ConditionStatus Read);
    private sealed record Row(LayerPair Route, int IdentityTruth, Source Source)
    {
        internal IdentityDecision Identity => Route.Identity.Decision switch
        { IdentityDecision.Match or IdentityDecision.NoMatch => Route.Identity.Decision, _ => IdentityDecision.Review };
        internal Verdict Assessment => Result(Source.Read, Identity);
        internal Verdict Truth => (IdentityTruth, Source.Truth) switch
        {
            (1, _) or (_, ConditionStatus.NotHit) => Verdict.NoHit,
            (0, ConditionStatus.Hit) => Verdict.Hit,
            _ => Verdict.Review
        };
    }

    /// <summary>The rules' stage readings of a Case's attached news, no model asked.</summary>
    internal static Dictionary<string, NewsStageReading> Stages(CaseInput input) =>
        CaseAnalyzer.StageReadingRequests(input).ToDictionary(r => r.ReadingKey, r => NewsStageReading.Read(r.Texts, r.Names, [])!);

    internal static void SelfCheck()
    {
        CheckCaseWorld();
        CheckConditions();
        CheckBurdens();
    }

    private static void CheckConditions()
    {
        var profile = new SourceProfile(ProfileKey.Of("DJ:1"), null, [], [], [], [], [], [], [], [], null, [], []);
        var row = new CandidateRow("", new("1"), null, false, ListFlags.None with { Rca = FlagValue.No });
        var conditions = SourceConditions.Determine(new(profile, row.IsRca, row.Flags ?? ListFlags.None), null, new DateOnly(2026, 11, 26));
        var unmapped = ReadCondition(conditions, ListType.Rca);
        if (unmapped != ConditionStatus.Unknown || Result(unmapped, IdentityDecision.Review) != Verdict.Review ||
            Result(unmapped, IdentityDecision.NoMatch) != Verdict.NoHit)
            throw new InvalidDataException("An uncategorised Profile with RCA cleared must retain its unknown condition.");
        var rca = conditions.Single() with { Type = ListType.Rca, Status = ConditionStatus.Hit };
        if (ReadCondition([.. conditions, rca], ListType.Rca) != ConditionStatus.Hit ||
            ReadCondition([rca], ListType.Pep) != ConditionStatus.NotHit)
            throw new InvalidDataException("Incorrect source condition precedence.");
    }

    private static void CheckBurdens()
    {
        var counts = new Table();
        foreach (var (read, identity, expected) in new[] {
            (ConditionStatus.Hit, IdentityDecision.NoMatch, Verdict.NoHit),
            (ConditionStatus.NotHit, IdentityDecision.Match, Verdict.NoHit),
            (ConditionStatus.Unknown, IdentityDecision.Match, Verdict.Review),
            (ConditionStatus.Hit, IdentityDecision.Match, Verdict.Hit) })
        {
            var result = Result(read, identity);
            if (result != expected) throw new InvalidDataException("Incorrect Case matrix cell.");
        }
        counts.Burdens.AddRange([3, 1, 2, 4]);
        var report = JsonSerializer.SerializeToElement(counts.Report());
        if (report.GetProperty("reviewCandidatesMedian").GetDouble() != 2.5 || report.GetProperty("reviewCandidatesP95").GetInt32() != 4)
            throw new InvalidDataException("Incorrect Case review burden.");
    }

    private static ConditionStatus ReadCondition(IReadOnlyList<SourceCondition> conditions, ListType type) =>
        conditions.FirstOrDefault(c => c.Type == type)?.Status ??
        conditions.FirstOrDefault(c => c.Type == ListType.Unknown)?.Status ?? ConditionStatus.NotHit;

    private static Verdict Result(ConditionStatus status, IdentityDecision identity) => AssessmentPolicy.Combine(status, identity) switch
    { ScreeningAssessment.Hit => Verdict.Hit, ScreeningAssessment.Review => Verdict.Review, _ => Verdict.NoHit };

    private static void Increment(Dictionary<string, int> counts, string key) => counts[key] = counts.GetValueOrDefault(key) + 1;

    internal sealed record Settings(JsonElement Config, string Source, string Density, int Seed, int Profiles,
        object? PopulationAudit, bool Answers, string? WorldTable, Action<FsCase>? Collect);

    internal static object Run(IReadOnlyList<FunnelPopulation> populations, Settings settings, CancellationToken token)
    {
        var measurement = new Measurement(settings);
        foreach (var original in populations) measurement.Measure(original, token);
        return measurement.Report(populations);
    }

    private sealed partial class Measurement
    {
        public object Report(IReadOnlyList<FunnelPopulation> populations)
        {
            int actualProfiles = populations[0].Profiles.Count;
            var sourcesUsed = populations.Select(p => new { p.SourceHash, p.PublicationDate });
            return settings.Answers ? Answers(actualProfiles, sourcesUsed) : Load(actualProfiles, sourcesUsed);
        }

        private object Answers(int actualProfiles, object sourcesUsed) => new
        {
            experiment = "case-answers",
            source = settings.Source,
            density = settings.Density,
            seed = settings.Seed,
            cases,
            requestedProfiles = settings.Profiles,
            actualProfiles,
            sources = sourcesUsed,
            results = new { measurement = new { causes, wrong, arms = tables.ToDictionary(t => t.Key, t => new { cases = t.Value.Report() }) } },
            caseWorld = "corrected",
            sourceLabels,
            screening,
            calendar = calendar.Report()
        };

        private object Load(int actualProfiles, object sourcesUsed) => new
        {
            experiment = "case-load",
            source = settings.Source,
            density = settings.Density,
            seed = settings.Seed,
            cases,
            requestedProfiles = settings.Profiles,
            actualProfiles,
            sources = sourcesUsed,
            populationAudit = settings.PopulationAudit,
            suppliedCounts,
            casesAsGiven = tables.ToDictionary(t => t.Key, t => t.Value.Report()),
            matrix,
            caseWorld = "corrected",
            sourceLabels,
            screening,
            calendar = calendar.Report()
        };
    }
}
