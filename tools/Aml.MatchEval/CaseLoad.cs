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
        internal Verdict Truth => IdentityTruth == 1 || Source.Truth == ConditionStatus.NotHit ? Verdict.NoHit :
            IdentityTruth == 0 && Source.Truth == ConditionStatus.Hit ? Verdict.Hit : Verdict.Review;
    }

    /// <summary>The rules' stage readings of a Case's attached news, no model asked.</summary>
    internal static Dictionary<string, NewsStageReading> Stages(CaseInput input) =>
        CaseAnalyzer.StageReadingRequests(input).ToDictionary(r => r.ReadingKey, r => NewsStageReading.Read(r.Texts, r.Names, [])!);

    internal static void SelfCheck()
    {
        CheckCaseWorld();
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

    internal static object Run(IReadOnlyList<FunnelPopulation> populations, JsonElement cfg, string source, string density,
        int seed, int profiles, object? populationAudit, bool answers, string? worldTable, Action<FsCase>? collect, CancellationToken token)
    {
        Dictionary<string, int> sourceLabels = [], screening = [], causes = [], wrong = [];
        Dictionary<string, long> matrix = [];
        Dictionary<string, Table> tables = [];
        Dictionary<int, int> suppliedCounts = [];
        var calendar = new CalendarExposure(worldTable);
        int cases = 0;
        foreach (var original in populations)
        {
            var rng = new Random(seed ^ 0x713a);
            var date = original.AnalysisDate;
            var roleRandom = new Random(seed ^ 0x9202);
            var items = new List<SourceProfile>(original.Profiles.Count);
            var news = original.News?.ToDictionary(x => x.Key, x => x.Value) ?? [];
            Dictionary<string, Source> sources = [];
            foreach (var initial in original.Profiles)
            {
                var p = initial;
                var key = p.ProfileKey.ToString();
                var (list, row) = original.Attachments?[key] ?? (source == "tw-cec" ? "Election" : "Sanction", null);
                bool official = original.Attachments == null;
                int scenario = official ? 0 : rng.Next(10);
                var truth = scenario < 7 ? ConditionStatus.Hit : scenario < 9 ? ConditionStatus.NotHit : ConditionStatus.Unknown;
                if (list == "Sanction")
                {
                    if (official) p = p with { Categories = [new("Sanctions Lists", null)], OfficialList = new("US Treasury", "OFAC SDN", "Active", null) };
                    else if (truth != ConditionStatus.Hit) p = p with { OfficialList = truth == ConditionStatus.Unknown ? null : (p.OfficialList ?? throw new InvalidDataException("Missing generated sanction entry.")) with { Status = "Inactive" } };
                }
                else if (list is "PEP" or "RCA")
                {
                    if (list == "PEP" && truth != ConditionStatus.Unknown)
                        p = p with
                        {
                            Roles = AdultRole(original.Facts![key].Birth, date, truth == ConditionStatus.NotHit, roleRandom)
                        };
                    if (list == "RCA" && truth != ConditionStatus.Hit)
                    {
                        p = p with { Categories = truth == ConditionStatus.NotHit ? [] : p.Categories, Relationships = [] };
                        row = new("", new(key), null, false, ListFlags.None with { Rca = FlagValue.No });
                    }
                    if (truth == ConditionStatus.Unknown) p = p with { Roles = [], Relationships = [] };
                }
                else if (list == "Election")
                {
                    p = p with { Categories = [new("Official List", null)], OfficialList = new("CEC", "Election candidates", "2022", null) };
                }
                else
                {
                    p = p with { Categories = [new("Adverse Media", null)] };
                    string story = truth switch { ConditionStatus.Hit => "因洗錢遭起訴。", ConditionStatus.NotHit => "獲判無罪確定。", _ => "案件結果待查。" };
                    news[key] = [.. news[key].Select(n => n with { Text = n.Text + "\n" + (p.Names.Count > 0 ? p.Names[0] : "當事人") + story })];
                }
                var type = list switch { "PEP" => ListType.Pep, "RCA" => ListType.Rca, "Sanction" => ListType.Sanction, "Election" => ListType.OtherOfficialList, _ => ListType.AdverseMedia };
                var conditions = SourceConditions.Determine(new(p, row?.IsRca ?? list == "RCA", row?.Flags ?? ListFlags.None),
                    NewsStageReading.Read(news.GetValueOrDefault(key)?.Select(n => n.Text).ToArray() ?? [], p.Names, []), date);
                var read = ReadCondition(conditions, type);
                var expected = SourceTruth(list, truth);
                Increment(sourceLabels, $"{list}/{truth}/{expected}/{read}");
                sources.Add(key, new(list, expected, read));
                items.Add(p);
            }
            var pop = original with { Profiles = items, News = news };
            var lookup = items.ToDictionary(p => p.ProfileKey.ToString());
            LayerScreen.RunSecond(pop, cfg, (q, pairs) =>
            {
                cases++;
                var near = pairs.Where(p => p.Rank > 0 && p.Strict is StrictGrade.OneError or StrictGrade.SameReading)
                    .OrderByDescending(p => p.Strict).ThenBy(p => p.Rank).ThenBy(p => p.Key, StringComparer.Ordinal).FirstOrDefault()?.Key;
                var rows = pairs.Where(p => p.ExactName || p.Key == near).Select(p =>
                {
                    int identityTruth = q.Own.TryGetValue(p.Key, out var same) ? same == true ? 0 : same == false ? 1 : 2 : source == "world" ? 1 : 3;
                    return new Row(p, identityTruth, sources[p.Key]);
                }).ToArray();
                if (collect != null)
                {
                    if (rows.Length > 0)
                        collect(new(q.Subject, date, rows.Select(r => new FsPair(lookup[r.Route.Key],
                            news.GetValueOrDefault(r.Route.Key) ?? [], r.Route.Identity, r.IdentityTruth,
                            r.Source.List, r.Source.Read, r.Source.Truth, r.Route.Strict)).ToArray(), q.Kind));
                    return;
                }
                foreach (var r in rows)
                    calendar.Add(q.Subject.DateOfBirth, lookup[r.Route.Key].DatesOfBirth, r.IdentityTruth, date);
                suppliedCounts[rows.Length] = suppliedCounts.GetValueOrDefault(rows.Length) + 1;
                var reached = rows.Select(r => r.Route.Key).ToHashSet();
                var positives = q.Own.Where(x => x.Value == true && sources[x.Key].Truth == ConditionStatus.Hit).ToArray();
                foreach (var pair in positives) Increment(screening, sources[pair.Key].List + (reached.Contains(pair.Key) ? "/seen-positive-profile" : "/missed-positive-profile"));
                if (positives.Length > 0) Increment(screening, positives.Any(x => reached.Contains(x.Key)) ? "cases/seen-positive" : "cases/missed-all-positive");
                Increment(screening, rows.Length == 0 ? "intake/empty" : "intake/nonempty");
                if (rows.Length == 0) return;
                if (!answers)
                    foreach (var row in rows)
                    {
                        string cell = $"today/{row.Source.List}/{row.Identity}/{row.Source.Read}/{row.Assessment}";
                        matrix[cell] = matrix.GetValueOrDefault(cell) + 1;
                    }
                IEnumerable<string> lists = answers ? rows.Select(r => r.Source.List).Distinct().Append("overall") : Lists;
                foreach (var list in lists)
                {
                    var selected = list == "overall" ? rows : rows.Where(r => r.Source.List == list).ToArray();
                    if (selected.Length == 0) continue;
                    var assessment = selected.Max(r => r.Assessment);
                    var truth = selected.Max(r => r.Truth);
                    string? cause = null;
                    if (answers && assessment == Verdict.Review)
                    {
                        var open = selected.Where(r => r.Assessment == Verdict.Review).ToArray();
                        var first = open[0].Route;
                        cause = selected.All(r => r.Identity != IdentityDecision.Review) ? "1-source-unknown" :
                            open.Length > 1 ? "2-multiple-open" :
                            first.Identity.Decision == IdentityDecision.Match ? "7-other/source-unknown/" + string.Join("+", first.Identity.ReasonCodes.Order(StringComparer.Ordinal)) :
                            ReviewCause(q.Subject, lookup[first.Key], first, date);
                    }
                    foreach (var group in new[] { "all", q.Edge ? "rare" : "ordinary" })
                    {
                        var key = $"today/{group}/{list}";
                        if (!tables.TryGetValue(key, out var table)) tables.Add(key, table = new());
                        table.Record(selected, assessment, truth);
                        if (cause != null) Increment(causes, $"{group}/{list}/{truth}/{cause}");
                    }
                    if (answers && Wrong(assessment, truth))
                        Increment(wrong, $"today/{list}/{assessment}/{Repair(selected, truth)}/{q.Kind}");
                }
            }, token);
        }
        int actualProfiles = populations[0].Profiles.Count;
        var sourcesUsed = populations.Select(p => new { p.SourceHash, p.PublicationDate });
        if (answers) return new
        {
            experiment = "case-answers",
            source,
            density,
            seed,
            cases,
            requestedProfiles = profiles,
            actualProfiles,
            sources = sourcesUsed,
            results = new { measurement = new { causes, wrong, arms = tables.ToDictionary(t => t.Key, t => new { cases = t.Value.Report() }) } },
            caseWorld = "corrected",
            sourceLabels,
            screening,
            calendar = calendar.Report()
        };
        return new
        {
            experiment = "case-load",
            source,
            density,
            seed,
            cases,
            requestedProfiles = profiles,
            actualProfiles,
            sources = sourcesUsed,
            populationAudit,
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
