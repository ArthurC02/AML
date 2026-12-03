using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Aml.Core.Identity;
using Aml.Core.Normalization;
using Aml.Core.Retrieval;
using Aml.Core.Scoring;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.MatchEval;

internal sealed record LayerPair(string Key, int Passes, int Baselines, int Grade, bool Document, int Rank, string Rule,
    string Direct, decimal Points, string[] Levels, string CustomerName, string ProfileName, bool NameBirth, string Today,
    bool ExactName = false, string PreviousRule = "", string Diverted = "", string PriorL3Rule = "", StrictGrade Strict = StrictGrade.None, bool DayFragment = false, bool CrossScript = false, double EvaluationMs = 0);

internal static partial class LayerScreen
{
    internal static SourceKind TextSource(IReadOnlyList<NewsItem> news) =>
        news.Any(n => n.Publisher == "合成地方法院") ? SourceKind.CourtJudgment : SourceKind.AllowlistedNews;

    private static readonly string[] Grades = ["unrelated", "alias", "near", "reading", "variant", "exact"];
    private static readonly Lazy<Reference> Pinned = new(() => new Reference());

    internal static double? TaiwanNameFrequency(string name, Gender? gender) => Pinned.Value.Frequency(name, gender);

    private sealed class Reference
    {
        private const string Commit = "4bb4e85dfa9a42a42c1d16588b20400f82515d6e";
        private readonly MethodInfo decide, estimate;
        private readonly object country;
        private readonly int population;
        private readonly Type genderType;
        private readonly Func<string, bool> qualifies;

        internal Reference()
        {
            var path = Environment.GetEnvironmentVariable("AML_LAYER_REFERENCE_CORE") ?? throw new InvalidOperationException("Set AML_LAYER_REFERENCE_CORE.");
            var assembly = new AssemblyLoadContext("NameBirthReference").LoadFromAssemblyPath(Path.GetFullPath(path));
            if (assembly.GetName().Name != "Aml.Core" || assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Contains(Commit, StringComparison.OrdinalIgnoreCase) != true)
                throw new InvalidDataException("The name and birth reference must be built from " + Commit);
            Type TypeOf(string name) => assembly.GetType("Aml.Core." + name, throwOnError: true)!;
            decide = TypeOf("Identity.IdentityDecisionPolicy").GetMethods().Single(m => m.Name == "Decide" && m.GetParameters().Length == 5);
            estimate = TypeOf("NameStatistics.NameFrequency").GetMethod("Estimate")!;
            genderType = TypeOf("Shared.Gender");
            var policy = TypeOf("NameStatistics.NameFrequencyPolicy").GetProperty("Default")!.GetValue(null)!;
            country = policy.GetType().GetMethod("For")!.Invoke(policy, ["TW"])!;
            var profile = country.GetType().GetProperty("Profile")!.GetValue(country)!;
            population = (int)profile.GetType().GetProperty("Population")!.GetValue(profile)!;
            qualifies = (Func<string, bool>)profile.GetType().GetProperty("Qualifies")!.GetValue(profile)!;
        }

        internal double? Frequency(string name, Gender? gender)
        {
            if (!qualifies(name)) return null;
            var result = estimate.Invoke(null, [name, gender.HasValue ? Enum.Parse(genderType, gender.Value.ToString()) : null, country]);
            return result == null ? null : (double)result.GetType().GetProperty("Namesakes")!.GetValue(result)! / population;
        }

        internal bool Match(ScreenedSubject subject, SourceProfile profile, IReadOnlyList<NewsItem> news, DateOnly date)
        {
            var args = decide.GetParameters();
            static object? Copy<T>(T value, Type type) => JsonSerializer.SerializeToElement(value).Deserialize(type);
            var result = decide.Invoke(null, [Copy(subject, args[0].ParameterType), Copy(profile, args[1].ParameterType),
                Copy(news, args[2].ParameterType), date, null])!;
            return ((IReadOnlyList<string>)result.GetType().GetProperty("ReasonCodes")!.GetValue(result)!) is ["DIRECT_NAME_BIRTH_MATCH", ..];
        }
    }

    private sealed record Parameters(double Floor, int Cap, int Years, int Partial, int[] Top, double[] BaselineFloors,
        string[] Shape, string[] Near, string[] Compounds)
    {
        internal static Parameters Read(JsonElement cfg)
        {
            T Get<T>(string key) => cfg.GetProperty(key).Deserialize<T>()!;
            var shape = Get<string[]>("surnameShapeGroups");
            return new(Get<double>("l1DiceFloor"), Get<int>("primaryCap"), Get<int>("birthToleranceYears"), Get<int>("minPartialLength"),
                Get<int[]>("topK"), Get<double[]>("baselineDiceFloors"), shape,
                [.. shape, .. Get<string[]>("keyboardRows"), .. Get<string[]>("homophoneGroups")],
                [.. Get<string[]>("compoundSurnames").OrderByDescending(s => s.Length)]);
        }
    }

    private sealed record Form(string Raw, string Key, HashSet<string> Grams, string[] Tokens, string[] Surnames,
        HashSet<string> Exact, HashSet<string> Readings);

    private static Form MakeForm(string raw, Parameters config)
    {
        var key = NameTerms.Key(raw);
        var tokens = NameTerms.Tokens(raw);
        var surname = NameTerms.IsCjk(key) ? config.Compounds.FirstOrDefault(s => key.StartsWith(NameTerms.Key(s), StringComparison.Ordinal))
            ?? key.EnumerateRunes().First().ToString() : raw.Contains(',') ? NameTerms.Key(raw.Split(',')[0]) : tokens.LastOrDefault() ?? "";
        var shape = config.Shape.Where(g => surname.Length > 0 && g.EnumerateRunes().Any(r => r.ToString() == surname));
        string[] surnames = surname.Length == 0 ? [] : [surname, .. Romanization.ReadingKeys(surname), .. shape];
        return new(raw, key, NameTerms.Grams(key), tokens, surnames, NameComparison.ExactKeys(raw).ToHashSet(StringComparer.Ordinal), NameTerms.ReadingKeys(raw));
    }

    private static bool OneEdit(string a, string b)
    {
        var x = a.EnumerateRunes().ToArray();
        var y = b.EnumerateRunes().ToArray();
        if (x.Length > y.Length) (x, y) = (y, x);
        if (y.Length - x.Length > 1) return false;
        var first = 0;
        while (first < x.Length && x[first] == y[first]) first++;
        return first == x.Length || (x.Length == y.Length ? x.AsSpan(first + 1) : x.AsSpan(first)).SequenceEqual(y.AsSpan(first + 1));
    }

    private static (int Grade, string A, string B) Grade(Form[] own, Form[] other, Parameters config)
    {
        (int Grade, string A, string B) best = (0, own.FirstOrDefault()?.Raw ?? "", other.FirstOrDefault()?.Raw ?? "");
        foreach (var a in own)
            foreach (var b in other)
            {
                var grade = a.Exact.Overlaps(b.Exact) ? a.Raw == b.Raw || NameComparison.CompareNames([a.Raw], [b.Raw]).Detail == null ? 5 : 4
                    : a.Readings.Overlaps(b.Readings) ? 3
                    : OneEdit(a.Key, b.Key) || SimilarGlyph(a.Key, b.Key, config.Near) ? 2
                    : Math.Min(a.Key.EnumerateRunes().Count(), b.Key.EnumerateRunes().Count()) >= config.Partial &&
                        (a.Key.Contains(b.Key, StringComparison.Ordinal) || b.Key.Contains(a.Key, StringComparison.Ordinal)) ? 1 : 0;
                if (grade > best.Grade) best = (grade, a.Raw, b.Raw);
                if (grade == 5) return best;
            }
        return best;
    }

    private static bool SimilarGlyph(string a, string b, string[] groups)
    {
        var x = a.EnumerateRunes().ToArray();
        var y = b.EnumerateRunes().ToArray();
        return x.Length == y.Length && x.Zip(y).All(t => t.First == t.Second ||
            groups.Any(g => g.Contains(t.First.ToString(), StringComparison.Ordinal) && g.Contains(t.Second.ToString(), StringComparison.Ordinal)));
    }

    internal static bool HasNameOrDocument(FunnelQuery q, SourceProfile p, JsonElement cfg)
    {
        var config = Parameters.Read(cfg);
        var index = new ProfileIndex([p]);
        return IdentityDecisionPolicy.SearchDocuments(q.Subject).Any(d => index.ByDocument(d).Count > 0) ||
            Grade(Forms(q.Subject.Names, config), Forms(p.Names, config), config).Grade > 0;
    }

    private static Form[] Forms(IReadOnlyList<string> names, Parameters config) =>
        [.. names.Where(NameComparison.IsName).Select(n => MakeForm(n, config)).Where(f => f.Key.Length > 0)];

    private sealed record Indexed(SourceProfile Profile, Form[] Forms, PartialDate[] Dates, string Tie);
    private sealed class Member
    {
        public int Passes, Baselines, Rank;
        public (int Grade, string A, string B) Name;
    }

    internal static void Run(FunnelPopulation pop, JsonElement cfg, Action<FunnelQuery, IReadOnlyList<LayerPair>, double[]> consume, CancellationToken token)
    {
        var config = Parameters.Read(cfg);
        _ = Pinned.Value;
        var date = pop.PublicationDate ?? new DateOnly(2026, 11, 26);
        var news = pop.News;
        var index = new ProfileIndex(pop.Profiles);
        var forms = pop.Profiles.SelectMany(p => p.Names).Concat(pop.Queries.SelectMany(q => q.Subject.Names)).Distinct(StringComparer.Ordinal)
            .Where(NameComparison.IsName).ToDictionary(n => n, n => MakeForm(n, config), StringComparer.Ordinal);
        Form[] Read(IReadOnlyList<string> names) => [.. names.Where(forms.ContainsKey).Select(n => forms[n]).Where(f => f.Key.Length > 0)];
        var profiles = pop.Profiles.Select(p => new Indexed(p, Read(p.Names), [.. p.DatesOfBirth.Where(d => d.IsRealDate(date))],
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(p.ProfileKey)))))
            .ToDictionary(p => p.Profile.ProfileKey, StringComparer.Ordinal);
        var byDate = profiles.Values.SelectMany(p => p.Dates.Where(d => d.Day.HasValue).Distinct().Select(d => (d, p))).ToLookup(t => t.d, t => t.p);
        static IEnumerable<(bool Reading, string Key)> NameKeys(Form f) => f.Exact.Select(k => (false, k))
            .Concat(f.Exact.Count == 0 ? [] : f.Readings.Select(k => (true, k)));
        var byName = profiles.Values.SelectMany(p => p.Forms.SelectMany(NameKeys).Distinct().Select(k => (k, p)))
            .ToLookup(t => t.k, t => t.p);
        var bySurnameYear = profiles.Values.SelectMany(p => (from d in p.Dates from f in p.Forms from s in f.Surnames select (d.Year, s))
            .Distinct().Select(key => (key, p))).ToLookup(t => t.key, t => t.p);
        var byGram = profiles.Values.SelectMany(p => p.Forms.SelectMany(f => f.Grams).Distinct().Select(g => (g, p))).ToLookup(t => t.g, t => t.p);
        var queries = pop.Queries.AsParallel().AsOrdered().WithDegreeOfParallelism(Math.Min(4, Environment.ProcessorCount))
            .WithCancellation(token).WithMergeOptions(ParallelMergeOptions.NotBuffered);
        foreach (var row in queries.Select(q =>
        {
            var start = Stopwatch.GetTimestamp();
            var subject = q.Subject;
            var own = Read(subject.Names);
            var dob = subject.DateOfBirth is { } day && day.IsRealDate(date) ? (PartialDate?)day : null;
            var members = new Dictionary<string, Member>(StringComparer.Ordinal);
            Member Get(string key)
            {
                if (!members.TryGetValue(key, out var m)) members.Add(key, m = new());
                return m;
            }
            foreach (var d in IdentityDecisionPolicy.SearchDocuments(subject))
                foreach (var c in index.ByDocument(d)) Get(c.ProfileKey).Passes |= 1;
            // A document hit can also be a name hit; measure the two independent passes before union.
            foreach (var nameKey in own.SelectMany(NameKeys).Distinct())
                foreach (var p in byName[nameKey]) Get(p.Profile.ProfileKey).Passes |= 2;
            if (dob is { Day: not null } full)
            {
                var ownTokens = own.SelectMany(f => f.Tokens).ToHashSet(StringComparer.Ordinal);
                foreach (var p in byDate[full])
                    if (p.Forms.Any(f => f.Tokens.Any(ownTokens.Contains))) Get(p.Profile.ProfileKey).Passes |= 4;
            }
            foreach (var p in own.SelectMany(f => f.Grams).Distinct().SelectMany(g => byGram[g]).DistinctBy(p => p.Profile.ProfileKey))
            {
                if (dob.HasValue && p.Dates.Length > 0 && p.Dates.All(d => d.IsMoreThanYearsApart(dob.Value, config.Years))) continue;
                if (subject.Gender.HasValue && p.Profile.Gender.HasValue && subject.Gender != p.Profile.Gender) continue;
                if (own.Any(a => p.Forms.Any(b => Dice(a, b) >= config.Floor))) Get(p.Profile.ProfileKey).Passes |= 8;
            }
            if (dob.HasValue)
                foreach (var s in own.SelectMany(f => f.Surnames).Distinct())
                    foreach (var p in bySurnameYear[(dob.Value.Year, s)]) Get(p.Profile.ProfileKey).Passes |= 16;
            var l1 = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            start = Stopwatch.GetTimestamp();
            foreach (var (key, m) in members) m.Name = Grade(own, profiles[key].Forms, config);
            var rank = 0;
            foreach (var m in members.OrderByDescending(x => (x.Value.Passes & 1) != 0).ThenByDescending(x => x.Value.Name.Grade)
                .ThenBy(x => profiles[x.Key].Tie, StringComparer.Ordinal)) m.Value.Rank = ++rank;
            var l2 = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            // The 078 baselines are measured on the same population and are outside the L1/L2 timers.
            var all = (1 << (1 + config.Top.Length + config.BaselineFloors.Length)) - 1;
            foreach (var candidate in index.Candidates(subject.Names, IdentityDecisionPolicy.SearchDocuments(subject)))
                Get(candidate.ProfileKey).Baselines = all;
            var ranked = index.Search(subject.Names, profiles.Count);
            if (ranked.Any(c => c.Truncated)) throw new InvalidDataException("Incomplete baseline search.");
            for (var i = 0; i < ranked.Count; i++)
            {
                var c = ranked[i];
                if (members.TryGetValue(c.ProfileKey, out var current) && current.Baselines == all) continue;
                var mask = 0;
                for (int j = 0; j < config.Top.Length; j++)
                    if (i < config.Top[j]) mask |= 1 << (1 + j);
                var similarity = forms.TryGetValue(c.MatchedName, out var f) && own.Length > 0 ? own.Max(a => Dice(a, f)) : 0;
                for (int j = 0; j < config.BaselineFloors.Length; j++)
                    if (similarity >= config.BaselineFloors[j]) mask |= 1 << (1 + config.Top.Length + j);
                if (mask != 0) Get(c.ProfileKey).Baselines |= mask;
            }
            double l3 = 0;
            var pairs = new List<LayerPair>(members.Count);
            foreach (var (key, m) in members)
            {
                token.ThrowIfCancellationRequested();
                var p = profiles[key];
                var doc = (m.Passes & 1) != 0;
                var retained = m.Rank > 0 && m.Rank <= config.Cap && (doc || m.Name.Grade > 0);
                if (!retained && (m.Baselines & 1) == 0)
                {
                    pairs.Add(new(key, m.Passes, m.Baselines, m.Name.Grade, doc, m.Rank, "", "REVIEW", 0, [], "", "", false, ""));
                    continue;
                }
                pairs.Add(Evaluate(subject, p.Profile, news?.GetValueOrDefault(key) ?? [], date, m, retained, out var directMs));
                if (retained) l3 += directMs;
            }
            return (q, pairs, times: new[] { l1, l2, l3 });
        })) consume(row.q, row.pairs, row.times);
    }

    private static double Dice(Form a, Form b) => a.Grams.Count + b.Grams.Count == 0 ? 0 :
        2d * a.Grams.Count(b.Grams.Contains) / (a.Grams.Count + b.Grams.Count);

    private static LayerPair Evaluate(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly date, Member m, bool retained,
        out double directMs, bool second = false, bool splitNames = false)
    {
        var start = Stopwatch.GetTimestamp();
        var r = IdentityDecisionPolicy.Decide(s, p, news, date);
        var today = r.Decision switch { IdentityDecision.Match => "MATCH", IdentityDecision.NoMatch => "NO_MATCH", _ => "REVIEW" };
        var direct = today;
        var rule = today == "REVIEW" ? "" : r.ReasonCodes[0];
        var original = rule;
        if (direct == "NO_MATCH" && r.HardConflict is ReasonCodes.FullDobConflict or ReasonCodes.DobConflict)
        {
            var secondary = IdentityDecisionPolicy.Decide(s with { DateOfBirth = null }, p, news, date);
            direct = secondary.Decision == IdentityDecision.NoMatch ? "NO_MATCH" : "REVIEW";
            rule = direct == "NO_MATCH" ? secondary.ReasonCodes[0] : "";
        }
        var prior = rule == "DIRECT_NAME_BIRTH_MATCH" ? "" : rule;
        string diverted = "";
        if (second)
        {
            // Different source name forms alone are common. One must agree closely with the customer, another
            // be unrelated to that agreement, and a structured identifier must contradict the customer.
            if (splitNames && new[] { EvidenceGroup.DateOfBirth, EvidenceGroup.Document, EvidenceGroup.Gender, EvidenceGroup.Nationality }
                .Any(field => r.Evidence.GetValueOrDefault(field)?.Status == ComparisonStatus.Conflict))
                diverted = "MERGED_PROFILE_EVIDENCE";
            else if (original is ReasonCodes.FullDobConflict or ReasonCodes.DobConflict or "DIRECT_NAME_BIRTH_MATCH")
                diverted = original;
            if (diverted.Length > 0) (direct, rule) = ("REVIEW", "");
        }
        directMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        string Level(EvidenceGroup field) => r.Evidence.GetValueOrDefault(field)?.Status switch
        {
            ComparisonStatus.Exact => "agree",
            ComparisonStatus.Partial => "partial",
            ComparisonStatus.Conflict => "conflict",
            _ => "missing"
        };
        var birth = r.Evidence[EvidenceGroup.DateOfBirth];
        var birthLevel = birth.Status != ComparisonStatus.Partial ? Level(EvidenceGroup.DateOfBirth) :
            birth.Detail == ReasonCodes.DobAgreesWithinTolerance ? "partial" :
            birth.Strength switch { Strength.Low => "year", Strength.Medium => "month", _ => "missing" };
        var otherConflict = r.Evidence.Values.Any(e => e.Direction == Direction.Conflict &&
            e.Group is not (EvidenceGroup.Name or EvidenceGroup.DateOfBirth or EvidenceGroup.Gender or EvidenceGroup.Nationality or EvidenceGroup.Document or EvidenceGroup.Address))
            || r.HardConflict is not (null or ReasonCodes.FullDobConflict or ReasonCodes.DobConflict or ReasonCodes.GenderConflict or ReasonCodes.NationalIdConflict or ReasonCodes.DocumentIdentityConflict);
        var levels = retained ? new[] { m.Name.A.Length == 0 || m.Name.B.Length == 0 ? "missing" : Grades[m.Name.Grade], birthLevel,
            Level(EvidenceGroup.Gender), Level(EvidenceGroup.Nationality), Level(EvidenceGroup.Document), Level(EvidenceGroup.Address),
            otherConflict ? "conflict" : "missing" } : [];
        var score = retained ? ScoringRule.Identity(r, !p.RecordType.Equals("Person", StringComparison.OrdinalIgnoreCase), ScoringPolicy.Proposed,
            text: TextSource(news)).Total : 0;
        var nameBirth = second ? original == "DIRECT_NAME_BIRTH_MATCH" :
            retained && s.DateOfBirth is { Day: not null } d && p.DatesOfBirth.Contains(d) && s.Gender.HasValue && s.Gender == p.Gender
                && Pinned.Value.Match(s, p, news, date);
        return new(p.ProfileKey, m.Passes, m.Baselines, m.Name.Grade, (m.Passes & 1) != 0, m.Rank, rule, direct, score, levels,
            m.Name.A, m.Name.B, nameBirth, today, second && m.Name.Grade == 5, second ? original : "", diverted, second ? prior : "");
    }
}
