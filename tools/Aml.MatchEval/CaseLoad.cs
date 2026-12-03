using System.Text.Json;
using Aml.Core.Identity;
using Aml.Core.Screening;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private static readonly string[] Modes = ["today", "conflict", "D-0.1", "D-0.01"];
    private static readonly string[] Lists = ["Sanction", "PEP", "RCA", "News", "Court", "Election", "overall"];
    private const double Floor = 0;
    private enum Verdict { NoHit, Review, Hit }
    private sealed record Source(string List, ConditionStatus Truth, ConditionStatus Read);
    private sealed record Row(LayerPair Route, ThirdPair Score, Source Source, bool Given);
    private sealed class Table
    {
        public int Cases, RightHit, WrongHit, RightNo, WrongNo, Review, UnknownTruthHit, UnknownTruthNo, SourceOnly;
        public readonly List<int> Burdens = [];
        private int wrongHitSource, mixedWrongHit, wrongNoSanction;
        private readonly Dictionary<string, int> wrongNoReasons = [];
        internal void RecordError(Verdict answer, IEnumerable<(Row Row, Verdict Assessment, string Label)> rows)
        {
            if (answer == Verdict.Hit)
            {
                var contributing = rows.Where(x => x.Assessment == Verdict.Hit).Select(x => x.Row.Score.Truth).ToArray();
                if (contributing.Contains(0))
                {
                    wrongHitSource++;
                    if (contributing.Contains(1)) mixedWrongHit++;
                }
                return;
            }
            var missed = rows.Where(x => x.Row.Score.Truth == 0 && x.Row.Source.Truth == ConditionStatus.Hit).ToArray();
            if (missed.Any(x => x.Row.Source.List == "Sanction")) wrongNoSanction++;
            foreach (var code in missed.Select(x => x.Label != "NO_MATCH" ? "source-reading" : x.Row.Route.Today == x.Label ? x.Row.Route.PreviousRule :
                    x.Row.Route.Direct == x.Label && x.Row.Route.Rule.Length > 0 ? x.Row.Route.Rule : "score-no-match").Distinct())
                Increment(wrongNoReasons, code);
        }

        internal object Report(bool audit = false)
        {
            Burdens.Sort();
            int? Quantile(double p) => Burdens.Count == 0 ? null : Burdens[(int)Math.Ceiling(p * Burdens.Count) - 1];
            double? Bound(int wrong, int correct) => wrong + correct == 0 ? null : FunnelCuts.ErrorUpper95(wrong, wrong + correct);
            var report = new
            {
                wrongNoHit = WrongNo,
                wrongNoUpper95 = Bound(WrongNo, RightNo),
                Cases,
                RightNo,
                RightHit,
                WrongHit,
                wrongHitUpper95 = Bound(WrongHit, RightHit),
                Review,
                UnknownTruthHit,
                UnknownTruthNo,
                SourceOnly,
                answeredShare = FunnelSample.Ratio(Cases - Review, Cases),
                reviewCandidatesMedian = Burdens.Count == 0 ? (double?)null : (Burdens[(Burdens.Count - 1) / 2] + Burdens[Burdens.Count / 2]) / 2d,
                reviewCandidatesP95 = Quantile(.95)
            };
            return audit ? Extend(report, new { wrongHitIdentity = WrongHit - wrongHitSource, wrongHitSource, mixedWrongHit, wrongNoSanction, wrongNoOther = WrongNo - wrongNoSanction, wrongNoReasons }) : report;
        }
    }
    internal static void SelfCheck()
    {
        CheckCaseWorld();
        CheckScoreContext();
        CheckPointBands();
        CheckApprovalEvidence();
        CheckBankMix();
        CheckSharpRates();
        // Relative masses for {}, {1}, {2}, {1,2} are 1, 3, 2, 6.
        var post = SubsetProbabilities([1, 1], [3, 2], [1, 2, 1]);
        if (Math.Abs(post[0] - .75) > 1e-12 || Math.Abs(post[1] - 2d / 3) > 1e-12 ||
            !AdjacentSwap("12345", "13245") || AdjacentSwap("12345", "14325") || AdjacentSwap("123", "123"))
            throw new InvalidDataException("Attachment competition or transposition check failed.");
        if (!DatePatterns(new(2002, 3, 12), new(91, 3, 12)).Contains("calendar") ||
            DatePatterns(new(2002, 3, 12), new(1991, 3, 12)).Contains("calendar") ||
            !DatePatterns(new(2002, 3, 12), new(2002, 12, 3)).Contains("swap-month-day") ||
            !DatePatterns(new(2002, 3, 12), new(2020, 3, 12)).Contains("date-transposition"))
            throw new InvalidDataException("Clerical date pattern check failed.");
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

    private static Verdict Result(ConditionStatus status, IdentityDecision identity) => AssessmentPolicy.Combine(status, identity) switch
    { ScreeningAssessment.Hit => Verdict.Hit, ScreeningAssessment.Review => Verdict.Review, _ => Verdict.NoHit };

    private sealed class Delta
    {
        public int Cases { get; set; }
        public int Changed { get; set; }
        public int TrueHitsGained { get; set; }
        public int AnsweredToReview { get; set; }
        public int KeptAnsweredByFloor { get; set; }
        public int SupplementalBelowFloor { get; set; }
    }

    private static T Bucket<T>(Dictionary<string, T> d, string key) where T : new() =>
        d.TryGetValue(key, out var value) ? value : d[key] = new();

    internal static object Run(IReadOnlyList<FunnelPopulation> populations, FunnelPopulation training, Layers.Frequencies frequencies,
        JsonElement cfg, JsonElement settings, string source, string density, int seed, int profiles, string digest,
        double dependence, bool fit, object? populationAudit, CancellationToken token, bool answers = false, JsonElement? frozen = null, bool bank = false, string? shares = null, SharpRates? rates = null, SharpSample? sample = null, string worldVersion = "legacy", bool bundle = false, JsonElement? scoreContext = null, string? worldTable = null, string? tableHash = null, bool scorecard = false, bool approval = false)
    {
        bool corrected = worldVersion == "corrected", audit = worldVersion != "legacy";
        Dictionary<string, int> sourceLabels = [], screening = [];
        var calendar = scoreContext.HasValue ? new CalendarExposure(worldTable) : null;
        int size = populations[0].Profiles.Count;
        double prior = size / cfg.GetProperty("formula").GetProperty("population").GetDouble();
        var formula = new ThirdEvidence(cfg, settings, new LayerScreen.ThirdNames(training, cfg), prior);
        Dictionary<string, Table> tables = [];
        Dictionary<string, Delta> changes = [];
        Dictionary<string, long> matrix = [];
        Dictionary<int, int> suppliedCounts = [];
        List<AttachedCase> attached = [], bankCases = [], sharpCases = [];
        int cases = 0;
        var binCount = new long[10];
        var binSame = new long[10];
        var binPredicted = new double[10];
        foreach (var original in populations)
        {
            var rng = new Random(seed ^ 0x713a);
            var date = original.PublicationDate ?? new DateOnly(2026, 11, 26);
            var roleRandom = new Random(seed ^ 0x9202);
            var items = new List<SourceProfile>(size);
            var news = original.News?.ToDictionary(x => x.Key, x => x.Value) ?? [];
            Dictionary<string, Source> sources = [];
            foreach (var initial in original.Profiles)
            {
                var p = initial;
                var key = p.ProfileKey;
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
                            Roles = corrected
                            ? AdultRole(scoreContext.HasValue ? original.Facts![key].ProfileBirth : original.Facts![key].Birth, date, truth == ConditionStatus.NotHit, roleRandom)
                            : [new("Minister", "Synthetic Ministry", new PartialDate(2015, 1, 1), truth == ConditionStatus.NotHit ? new PartialDate(2016, 1, 1) : null)]
                        };
                    if (list == "RCA" && truth != ConditionStatus.Hit)
                    {
                        p = p with { Categories = truth == ConditionStatus.NotHit ? [] : p.Categories, Relationships = [] };
                        row = new("", key, null, false, ListFlags.None with { Rca = FlagValue.No });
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
                var conditions = SourceConditions.DetermineWithNews(p, row?.IsRca ?? list == "RCA",
                    news.GetValueOrDefault(key)?.Select(n => n.Text).ToArray() ?? [], row?.Flags, date);
                var read = conditions.FirstOrDefault(c => c.Type == type)?.Status ?? ConditionStatus.NotHit;
                var expected = SourceTruth(list, truth);
                if (audit) Increment(sourceLabels, $"{list}/{truth}/{expected}/{read}");
                sources.Add(key, new(list, corrected ? expected : truth, read));
                items.Add(p);
            }
            var pop = original with { Profiles = items, News = news };
            var lookup = items.ToDictionary(p => p.ProfileKey);
            var targets = pop.Queries.SelectMany(q => q.Own.Keys).ToHashSet(StringComparer.Ordinal);
            var contexts = bank && source == "world" ? (scoreContext is { } parameters ? ScoreProfiles(pop, seed, date, parameters) : BankProfiles(pop, seed, date)) : null;
            var attach = new Random(seed ^ 0x9273);
            LayerScreen.RunSecond(pop, cfg, (q, pairs, _) =>
            {
                cases++;
                var near = corrected ? pairs.Where(p => p.Rank > 0 && p.Strict is StrictGrade.OneError or StrictGrade.SameReading)
                    .OrderByDescending(p => p.Strict).ThenBy(p => p.Rank).ThenBy(p => p.Key, StringComparer.Ordinal).FirstOrDefault()?.Key :
                    attach.NextDouble() < .1 ? pairs.Where(p => p.Rank > 0 && p.Strict == StrictGrade.OneError && !q.Own.ContainsKey(p.Key) && (source != "world" || !targets.Contains(p.Key)))
                    .MinBy(p => p.Rank)?.Key : null;
                List<Row> rows = [];
                foreach (var p in pairs.Where(p => p.Levels.Length > 0))
                {
                    bool own = q.Own.TryGetValue(p.Key, out var same);
                    var given = corrected ? p.ExactName || p.Key == near : own || (source != "world" || !targets.Contains(p.Key)) && (p.ExactName || p.Key == near);
                    if (answers && !given) continue;
                    var profile = lookup[p.Key];
                    var score = formula.Read(q, profile, p, frequencies.Read(q.Subject, profile, p, null, true, !corrected || q.HanStyle, !corrected || original.Facts?.GetValueOrDefault(p.Key)?.HanStyle == true),
                        own ? same == true ? 0 : same == false ? 1 : 2 : source == "world" ? 1 : 3, own, date);
                    rows.Add(new(p, score, sources[p.Key], given));
                    if (given) calendar?.Add(q.Subject, profile, score.Truth, date);
                    if (source == "world" && given && score.Truth < 2 && score.Direct == "REVIEW")
                    {
                        int bin = Math.Min(9, (int)(score.Posterior * 10));
                        binCount[bin]++;
                        if (score.Truth == 0) binSame[bin]++;
                        binPredicted[bin] += score.Posterior;
                    }
                }
                int supplied = rows.Count(r => r.Given);
                suppliedCounts[supplied] = suppliedCounts.GetValueOrDefault(supplied) + 1;
                var truthRows = rows.Where(r => r.Given).ToArray();
                if (audit)
                {
                    var reached = truthRows.Select(r => r.Route.Key).ToHashSet();
                    var positives = q.Own.Where(x => x.Value == true && sources[x.Key].Truth == ConditionStatus.Hit).ToArray();
                    foreach (var pair in positives) Increment(screening, sources[pair.Key].List + (reached.Contains(pair.Key) ? "/seen-positive-profile" : "/missed-positive-profile"));
                    if (positives.Length > 0) Increment(screening, positives.Any(x => reached.Contains(x.Key)) ? "cases/seen-positive" : "cases/missed-all-positive");
                    Increment(screening, supplied == 0 ? "intake/empty" : "intake/nonempty");
                }
                if (bundle)
                {
                    var plain = truthRows.Select(r => Observe(q, r, lookup[r.Route.Key], news.GetValueOrDefault(r.Route.Key) ?? [], date)).ToArray();
                    Candidate Context(Candidate c) => BankContext(q, lookup[c.Row.Route.Key], c, contexts?.GetValueOrDefault(c.Row.Route.Key), date);
                    if (supplied > 0 || !corrected) attached.Add(new(q.Kind, q.Edge, plain));
                    bankCases.Add(new(q.Kind, q.Edge, plain.Select(Context).ToArray()));
                    sharpCases.Add(new(q.Kind, q.Edge, truthRows.Select(r =>
                        Context(Observe(q, r, lookup[r.Route.Key], news.GetValueOrDefault(r.Route.Key) ?? [], date, sharp: true))).ToArray()));
                }
                if (answers && corrected && supplied == 0 && !bank) return;
                if (answers)
                {
                    var observed = truthRows.Select(r =>
                    {
                        var profile = lookup[r.Route.Key];
                        var candidate = Observe(q, r, profile, news.GetValueOrDefault(r.Route.Key) ?? [], date, rates != null || sample != null, scoreContext.HasValue, approval);
                        return bank ? BankContext(q, profile, candidate, contexts?.GetValueOrDefault(r.Route.Key), date) : candidate;
                    }).ToArray();
                    if (sample != null)
                    {
                        foreach (var r in observed) sample.Add(r.Row.Score.Truth, [.. r.Fields, scoreContext.HasValue ? ScoreNameLevel(r) : r.Row.Route.Strict.ToString()]);
                        return;
                    }
                    attached.Add(new(q.Kind, q.Edge, observed));
                    return;
                }
                bool Strict(Row r) => r.Route.Rank > 0 && r.Route.Rank <= cfg.GetProperty("primaryCap").GetInt32() &&
                    (r.Route.Document || r.Route.Strict >= StrictGrade.OneError || r.Route.DayFragment);
                Verdict Truth(Row r) => r.Score.Truth == 1 || r.Source.Truth == ConditionStatus.NotHit ? Verdict.NoHit :
                    r.Score.Truth == 0 && r.Source.Truth == ConditionStatus.Hit ? Verdict.Hit : Verdict.Review;
                var truthByList = Lists.ToDictionary(l => l, l => truthRows.Where(r => l == "overall" || r.Source.List == l)
                    .Select(Truth).DefaultIfEmpty().Max());
                foreach (string mode in Modes)
                {
                    Dictionary<string, Verdict> baseResults = [];
                    for (int variant = 0; variant < 3; variant++)
                    {
                        var candidates = rows.Where(r => r.Given || variant == 1 && r.Route.Baselines != 0 || variant == 2 && Strict(r)).ToArray();
                        var labels = mode.StartsWith('D') ? ThirdExperiment.Decide(candidates.Select(r => r.Score).ToArray(), mode == "D-0.1" ? .1 : .01,
                            Floor, "margin", 10, 7, false, true, candidates.Select(r => r.Route.Document || (r.Score.Protect & 1) != 0 || r.Route.Strict == StrictGrade.SameName).ToArray()) :
                            candidates.Select(r => mode == "today" ? r.Route.Today : r.Score.Direct).ToArray();
                        var assessments = new Verdict[candidates.Length];
                        for (int i = 0; i < candidates.Length; i++)
                        {
                            var r = candidates[i];
                            var id = labels[i] switch { "MATCH" => IdentityDecision.Match, "NO_MATCH" => IdentityDecision.NoMatch, _ => IdentityDecision.Review };
                            assessments[i] = Result(r.Source.Read, id);
                            if (variant == 0)
                            {
                                var cell = $"{mode}/{r.Source.List}/{id}/{r.Source.Read}/{assessments[i]}";
                                matrix[cell] = matrix.GetValueOrDefault(cell) + 1;
                            }
                        }
                        foreach (string list in Lists)
                        {
                            var indices = Enumerable.Range(0, candidates.Length).Where(i => list == "overall" || candidates[i].Source.List == list).ToArray();
                            var answer = indices.Select(i => assessments[i]).DefaultIfEmpty().Max();
                            var weak = indices.Where(i => variant != 0 && !candidates[i].Given && assessments[i] == Verdict.Review &&
                                candidates[i].Score.Protect == 0 && candidates[i].Score.Posterior < Floor).ToHashSet();
                            var beforeFloor = answer;
                            if (weak.Count > 0) answer = indices.Except(weak).Select(i => assessments[i]).DefaultIfEmpty().Max();
                            var truth = truthByList[list];
                            if (variant == 0) baseResults[list] = answer;
                            if (list != "overall" && indices.Length == 0) continue;
                            foreach (string group in new[] { "all", q.Edge ? "rare" : "ordinary" })
                            {
                                string key = $"{mode}/{group}/{list}";
                                if (variant != 0)
                                {
                                    var d = Bucket(changes, $"{variant}/{key}");
                                    d.Cases++;
                                    d.SupplementalBelowFloor += weak.Count;
                                    if (beforeFloor == Verdict.Review && answer != Verdict.Review) d.KeptAnsweredByFloor++;
                                    if (baseResults[list] != answer) d.Changed++;
                                    if (answer == Verdict.Hit && baseResults[list] != answer &&
                                        indices.Any(i => (!corrected || !candidates[i].Given) && assessments[i] == Verdict.Hit && Truth(candidates[i]) == Verdict.Hit)) d.TrueHitsGained++;
                                    if (answer == Verdict.Review && baseResults[list] != answer) d.AnsweredToReview++;
                                    continue;
                                }
                                if (corrected && supplied == 0) continue;
                                var t = Bucket(tables, key);
                                t.Cases++;
                                if (audit && Wrong(answer, truth))
                                    t.RecordError(answer, indices.Select(i => (candidates[i], assessments[i], labels[i])));
                                if (answer == Verdict.Review)
                                {
                                    t.Review++;
                                    var pending = indices.Where(i => assessments[i] == Verdict.Review).ToArray();
                                    t.Burdens.Add(pending.Length);
                                    if (pending.All(i => labels[i] == "MATCH" && candidates[i].Source.Read == ConditionStatus.Unknown)) t.SourceOnly++;
                                }
                                else if (truth == Verdict.Review) { if (answer == Verdict.Hit) t.UnknownTruthHit++; else t.UnknownTruthNo++; }
                                else if (answer == Verdict.NoHit) { if (answer == truth) t.RightNo++; else t.WrongNo++; }
                                else if (answer == truth) t.RightHit++; else t.WrongHit++;
                            }
                        }
                    }
                }
            }, token, strict: true, caseStudy: true, observable: corrected);
        }
        if (sample != null) return sample.Complete;
        object Report(object value) => calendar != null ? Extend(value, new { caseWorld = worldVersion, calendar = calendar.Report(), tableSha256 = tableHash, screening }) : audit ? Extend(value, new { caseWorld = worldVersion, sourceLabels, screening }) : value;
        if (answers) return Report(new
        {
            experiment = approval ? "approval-card" : scorecard ? "scorecard" : scoreContext.HasValue ? "score-items" : rates != null ? "sharp-evidence" : bank ? "bank-mix" : "case-answers",
            mode = fit ? "fit" : "frozen",
            source,
            density,
            seed,
            cases,
            requestedProfiles = profiles,
            dependence,
            parameterSha256 = digest,
            actualProfiles = size,
            sources = populations.Select(p => new { p.SourceHash, p.PublicationDate }),
            results = bank ? MeasureBank(attached, frozen, seed, source != "world", shares, rates, audit, scoreContext.HasValue, scorecard, approval) : MeasureAnswers(attached, frozen, source == "world", audit)
        });
        var load = Report(new
        {
            experiment = "case-load",
            mode = fit ? "fit" : "frozen",
            source,
            density,
            seed,
            cases,
            requestedProfiles = profiles,
            actualProfiles = size,
            sources = populations.Select(p => new { p.SourceHash, p.PublicationDate }),
            populationAudit,
            dependence,
            parameterSha256 = digest,
            prior,
            floor = Floor,
            suppliedCounts,
            calibration = Enumerable.Range(0, 10).Select(i => new
            {
                bin = i,
                labelled = binCount[i],
                same = binSame[i],
                meanPredicted = binCount[i] == 0 ? (double?)null : binPredicted[i] / binCount[i],
                observed = binCount[i] == 0 ? (double?)null : (double)binSame[i] / binCount[i]
            }),
            casesAsGiven = tables.ToDictionary(x => x.Key, x => x.Value.Report(audit)),
            changes,
            matrix
        });
        if (!bundle) return load;
        JsonElement? Model(string name) => frozen?.GetProperty("results").GetProperty(name);
        return Report(new
        {
            experiment = "case-world",
            mode = fit ? "fit" : "frozen",
            source,
            density,
            seed,
            cases,
            requestedProfiles = profiles,
            dependence,
            parameterSha256 = digest,
            results = new
            {
                rates,
                load,
                answers = new { results = MeasureAnswers(attached, Model("answers"), source == "world", audit) },
                bank = new { results = MeasureBank(bankCases, Model("bank"), seed, source != "world", shares, null, audit) },
                sharp = new { results = MeasureBank(sharpCases, Model("sharp"), seed, source != "world", shares, rates, audit) }
            }
        });
    }
}
