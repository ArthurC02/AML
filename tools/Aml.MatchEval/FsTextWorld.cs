using System.Globalization;
using System.Text.Json;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;

namespace Aml.MatchEval;

internal sealed record FsTextKind(IReadOnlyDictionary<string, double> Rates, string Reason);
internal sealed record FsTextErrors(IReadOnlyDictionary<string, string> Kinds, IReadOnlyDictionary<string, double> Settings,
    string SettingsReason, string Deliver);

/// <summary>fs-text-world.json: how often the world writes each text the product reads, and the error settings.</summary>
internal sealed record FsTextSettings(IReadOnlyDictionary<string, FsTextKind> Presence, FsTextErrors Errors)
{
    internal static readonly string[] Kinds = ["newsGender", "newsAge", "newsBirthDate", "notesBirthYear", "notesEvent"];
    private static readonly string[] ErrorKinds = ["wrongGenderWord", "misattributedItem", "wrongYear"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "fs-text-world.json");

    internal static FsTextSettings Load(string path)
    {
        var read = JsonSerializer.Deserialize<FsTextSettings>(File.ReadAllText(path), Json)
            ?? throw new InvalidDataException("Empty text-world settings.");
        static bool Probability(double p) => p is >= 0 and <= 1;
        if (read.Presence is null || read.Errors?.Settings is null || read.Errors.Kinds is null ||
            !Kinds.All(k => read.Presence.TryGetValue(k, out var kind) && kind.Rates.Values.All(Probability) && !string.IsNullOrWhiteSpace(kind.Reason)) ||
            read.Presence.Keys.Except(Kinds).Any() || !read.Errors.Settings.Values.All(Probability) ||
            !read.Errors.Settings.ContainsKey(read.Errors.Deliver) ||
            read.Presence["newsAge"].Rates.Any(r => r.Value + read.Presence["newsBirthDate"].Rates.GetValueOrDefault(r.Key) > 1) ||
            !ErrorKinds.All(read.Errors.Kinds.ContainsKey))
            throw new InvalidDataException("Invalid text-world settings.");
        return read;
    }

    internal double Rate(string kind, string list) => Presence[kind].Rates.GetValueOrDefault(list);
}

/// <summary>Per kind: text generated, with which error, and how often the product's reader read what was written.</summary>
internal sealed class FsTextStats
{
    internal sealed class Tally
    {
        public long Generated { get; set; }
        public long Misattributed { get; set; }
        public long WrongGenderWord { get; set; }
        public long WrongYear { get; set; }
        public long Read { get; set; }
        public long SkippedNoLatinName { get; set; }
        public double? ReadRate => Generated == 0 ? null : (double)Read / Generated;
    }

    public SortedDictionary<string, Tally> Kinds { get; } = new(FsTextSettings.Kinds.ToDictionary(k => k, _ => new Tally()), StringComparer.Ordinal);
    public long ProfilesWithText { get; set; }
    public long Profiles { get; set; }
}

/// <summary>
/// Adds the text the product reads (handoff 110, rule 1) to a generated world before any customer is compared. Every value
/// is written for the Profile's own person (its latent birth and gender), then errors apply at the setting's rate to every
/// Profile alike: the generator never sees a customer or the truth. Each generated sentence is read back through the
/// product on a probe pair built from what was written, and counted as read only when the expected level or rule appears.
/// </summary>
internal static class FsTextWorld
{
    private const int Draws = 18;
    private static readonly int[] Slips = [1, -1, 10, -10];

    private sealed record Person(DateOnly? Birth, bool? Female);

    internal static Func<FunnelPopulation, FunnelPopulation> For(int seed, FsTextSettings settings, double errorRate, FsTextStats stats) =>
        population => Apply(population, seed, settings, errorRate, stats);

    internal static FunnelPopulation Apply(FunnelPopulation pop, int seed, FsTextSettings settings, double errorRate, FsTextStats stats)
    {
        var table = WorldComposition.Load(null);
        var first = new DateOnly(table["firstYear"]!.GetValue<int>(), 1, 1);
        var last = new DateOnly(table["lastYear"]!.GetValue<int>(), 12, 31);
        double femaleChance = table["femaleChance"]!.GetValue<double>();
        var asOf = pop.AnalysisDate;
        var rng = new Random(seed ^ 0x110);
        var news = pop.News?.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal) ?? [];
        var profiles = new List<SourceProfile>(pop.Profiles.Count);
        foreach (var original in pop.Profiles)
        {
            // A fixed number of draws per Profile: the three settings share every presence and error draw.
            var u = new double[Draws];
            for (int i = 0; i < u.Length; i++) u[i] = rng.NextDouble();
            stats.Profiles++;
            var p = original;
            var list = pop.Attachments![p.ProfileKey.ToString()].List;
            var facts = pop.Facts![p.ProfileKey.ToString()];
            var own = new Person(facts.Birth, facts.Female);
            var other = new Person(DateOnly.FromDayNumber(first.DayNumber + (int)(u[15] * (last.DayNumber - first.DayNumber + 1))), u[14] < femaleChance);
            bool generated = false;

            if (news.TryGetValue(p.ProfileKey.ToString(), out var items) && items.Count > 0 && items[0].PublishedOn is { Precision: DatePrecision.Day } on)
            {
                bool misattributed = u[4] < errorRate;
                var person = misattributed ? other : own;
                var at = new DateOnly(on.Year, on.Month!.Value, on.Day!.Value);
                List<string> parts = [];
                List<Action<NewsItem>> probes = [];
                if (u[0] < settings.Rate("newsGender", list) && person.Female is { } female)
                {
                    bool wrong = u[7] < errorRate;
                    bool written = wrong ? !female : female;
                    parts.Add(written ? "女" : "男");
                    var tally = Count("newsGender", misattributed, wrong, false);
                    probes.Add(item => Probe(tally, Subject(p, written ? Gender.Female : Gender.Male, null), p, item, asOf, "STATED_GENDER:AGREES"));
                }
                double birthRate = settings.Rate("newsBirthDate", list), ageRate = settings.Rate("newsAge", list);
                if (person.Birth is { } b && u[1] < birthRate + ageRate)
                {
                    bool wrong = u[8] < errorRate;
                    int slip = wrong ? Slips[(int)(u[11] * Slips.Length)] : 0;
                    if (u[1] < birthRate)
                    {
                        int year = b.Year + slip;
                        var written = new DateOnly(year, b.Month, b.Month == 2 && b.Day == 29 && !DateTime.IsLeapYear(year) ? 28 : b.Day);
                        parts.Add(string.Create(CultureInfo.InvariantCulture, $"民國{year - 1911}年{written.Month}月{written.Day}日生"));
                        var tally = Count("newsBirthDate", misattributed, false, wrong);
                        probes.Add(item => Probe(tally, Subject(p, null, Day(written)), p, item, asOf, "STATED_BIRTH_DATE:AGREES"));
                    }
                    else
                    {
                        int age = AgeAt(b, at) + slip;
                        if (age > 0)
                        {
                            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{age}歲"));
                            var tally = Count("newsAge", misattributed, false, wrong);
                            // Born half a year before the age's birthday: exactly that age on the report date.
                            var born = at.AddYears(-age).AddMonths(-6);
                            probes.Add(item => Probe(tally, Subject(p, null, Day(born)), p, item, asOf, "STATED_AGE:AGREES"));
                        }
                    }
                }
                if (parts.Count > 0)
                {
                    generated = true;
                    var name = p.Names.Count > 0 ? p.Names[0] : "當事人";
                    var item = items[0] with { Text = items[0].Text + "\n" + name + "（" + string.Join("，", parts) + "）。" };
                    news[p.ProfileKey.ToString()] = [item, .. items.Skip(1)];
                    foreach (var probe in probes) probe(item);
                }
            }

            if (p.Notes is { } notes)
            {
                var latin = p.Names.FirstOrDefault(n => n.Any(char.IsAsciiLetter));
                List<string> sentences = [];
                if (u[2] < settings.Rate("notesBirthYear", list))
                {
                    bool misattributed = u[5] < errorRate;
                    if ((misattributed ? other : own).Birth is { } b)
                    {
                        if (latin is null) stats.Kinds["notesBirthYear"].SkippedNoLatinName++;
                        else
                        {
                            bool wrong = u[9] < errorRate;
                            int year = b.Year + (wrong ? Slips[(int)(u[12] * Slips.Length)] : 0);
                            var sentence = string.Create(CultureInfo.InvariantCulture, $"{latin} was born in {year}.");
                            sentences.Add(sentence);
                            var tally = Count("notesBirthYear", misattributed, false, wrong);
                            var result = Decide(Subject(p, null, new PartialDate(year + 5, 6, 15)), Alone(p, sentence), [], asOf);
                            if (result.ReasonCodes.Contains(ReasonCodes.NotesBirthDateConflict)) tally.Read++;
                        }
                    }
                }
                if (u[3] < settings.Rate("notesEvent", list))
                {
                    bool misattributed = u[6] < errorRate;
                    if ((misattributed ? other : own).Birth is { } b && b.Year + 18 <= asOf.Year - 1)
                    {
                        if (latin is null) stats.Kinds["notesEvent"].SkippedNoLatinName++;
                        else
                        {
                            bool wrong = u[10] < errorRate;
                            int from = b.Year + 18, span = asOf.Year - 1 - from + 1;
                            int year = from + (int)(u[misattributed ? 17 : 16] * span) + (wrong ? Slips[(int)(u[13] * Slips.Length)] : 0);
                            var sentence = string.Create(CultureInfo.InvariantCulture, $"{latin} was fined in {year}.");
                            sentences.Add(sentence);
                            var tally = Count("notesEvent", misattributed, false, wrong);
                            var result = Decide(Subject(p, null, new PartialDate(year + 1, 1, 1)), Alone(p, sentence), [], asOf);
                            if (result.MatchWeight?.Terms.Any(t => t.Level == "TEMPORAL_ROLE:AGE_IMPLAUSIBLE") == true) tally.Read++;
                        }
                    }
                }
                if (sentences.Count > 0)
                {
                    generated = true;
                    var english = string.Join(" ", sentences);
                    List<ProfileNotePart> parts = notes.Parts.Any(x => x.Label == "Profile")
                        ? notes.Parts.Select(x => x.Label == "Profile" ? x with { Text = x.Text + " " + english } : x).ToList()
                        : [.. notes.Parts, new ProfileNotePart("Profile", english)];
                    p = p with { Notes = notes with { Raw = notes.Raw + " " + english, Parts = parts } };
                }
            }
            if (generated) stats.ProfilesWithText++;
            profiles.Add(p);
        }
        return pop with { Profiles = profiles, News = news };

        FsTextStats.Tally Count(string kind, bool misattributed, bool wrongWord, bool wrongYear)
        {
            var tally = stats.Kinds[kind];
            tally.Generated++;
            if (misattributed) tally.Misattributed++;
            if (wrongWord) tally.WrongGenderWord++;
            if (wrongYear) tally.WrongYear++;
            return tally;
        }
    }

    private static int AgeAt(DateOnly birth, DateOnly on) => on.Year - birth.Year - (on < birth.AddYears(on.Year - birth.Year) ? 1 : 0);

    private static PartialDate Day(DateOnly d) => new(d.Year, d.Month, d.Day);

    private static ScreenedSubject Subject(SourceProfile p, Gender? gender, PartialDate? birth) =>
        new(SubjectRole.Customer, null, [p.Names.Count > 0 ? p.Names[0] : "當事人"], gender, birth, [], null, null, null, null, [], []);

    // The probe pair: the Profile without its own gender, birth dates and roles, so only the written text can compare.
    private static SourceProfile Bare(SourceProfile p) => p with { Gender = null, DatesOfBirth = [], Roles = [], Notes = null, Documents = [] };

    private static SourceProfile Alone(SourceProfile p, string sentence) =>
        Bare(p) with { Notes = new("Profile: " + sentence, p.ProfileKey.ToString(), [new("Profile", sentence)]) };

    private static IdentityResult Decide(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly asOf) =>
        IdentityDecisionPolicy.Decide(new(s, p, news, asOf));

    private static void Probe(FsTextStats.Tally tally, ScreenedSubject s, SourceProfile p, NewsItem item, DateOnly asOf, string level)
    {
        if (Decide(s, Bare(p), [item], asOf).MatchWeight?.Terms.Any(t => t.Level == level && t.Restates is null) == true) tally.Read++;
    }

    /// <summary>Which negative terms brought each same person to the NO_MATCH guard, and which support each stranger to the MATCH guard.</summary>
    internal static object GuardCombinations(IReadOnlyList<FsCase> cases, FellegiSunterParameters set, CancellationToken token)
    {
        SortedDictionary<string, int> same = new(StringComparer.Ordinal), strangers = new(StringComparer.Ordinal);
        SortedDictionary<string, int> sameByList = new(StringComparer.Ordinal);
        foreach (var c in cases)
        {
            token.ThrowIfCancellationRequested();
            foreach (var p in c.Pairs)
            {
                if (p.IdentityTruth == 0)
                {
                    var low = IdentityDecisionPolicy.Decide(new(c.Subject, p.Profile, p.News, c.Date),
                        new(matchWeight: set with { NoMatchAtOrBelow = double.MaxValue, MatchAtOrAbove = null }));
                    if (!low.ReasonCodes.Contains(ReasonCodes.FsWeightNoMatch)) continue;
                    sameByList[p.List] = sameByList.GetValueOrDefault(p.List) + 1;
                    var key = (p.List == "Sanction" ? "Sanction: " : "other: ") + string.Join(" + ",
                        low.MatchWeight!.Terms.Where(t => t.Weight <= set.InformativeNegativeWeight).Select(t => t.Level).Order(StringComparer.Ordinal));
                    same[key] = same.GetValueOrDefault(key) + 1;
                }
                else if (p.IdentityTruth == 1)
                {
                    var high = IdentityDecisionPolicy.Decide(new(c.Subject, p.Profile, p.News, c.Date),
                        new(matchWeight: set with { NoMatchAtOrBelow = null, MatchAtOrAbove = double.MinValue }));
                    if (!high.ReasonCodes.Contains(ReasonCodes.FsWeightMatch)) continue;
                    var key = string.Join(" + ", high.Evidence.Values.Where(e => e.IsSupport && e.Strength >= Strength.High)
                        .Select(e => EnumCodes.Code(e.Group)).Order(StringComparer.Ordinal)) + " / " + c.Kind;
                    strangers[key] = strangers.GetValueOrDefault(key) + 1;
                }
            }
        }
        return new { samePersonsAtNoMatchGuard = same, sameByList, strangersAtMatchGuard = strangers };
    }

    /// <summary>Pairs of the same Cases whose source reading differs once the text is added (the text should leave it alone).</summary>
    internal static object SourceReadChanges(IReadOnlyList<IReadOnlyList<FsCase>> withText, IReadOnlyList<IReadOnlyList<FsCase>> without)
    {
        long compared = 0, changed = 0, unmatched = 0;
        foreach (var (a, b) in withText.Zip(without))
        {
            if (a.Count != b.Count) { unmatched += Math.Abs(a.Count - b.Count); continue; }
            for (int i = 0; i < a.Count; i++)
            {
                var plain = b[i].Pairs.ToDictionary(p => p.Profile.ProfileKey);
                foreach (var p in a[i].Pairs)
                {
                    if (!plain.TryGetValue(p.Profile.ProfileKey, out var q)) { unmatched++; continue; }
                    compared++;
                    if (p.SourceRead != q.SourceRead) changed++;
                }
            }
        }
        return new { compared, changed, unmatched };
    }

    internal static void SelfCheck()
    {
        // A Court Profile with a stated gender and birth date, a News Profile with a stated age, a Sanction Profile with both
        // notes sentences: every written value must be read back, and the same seed must write the same text.
        NewsItem Item(string id) => new(new(id), null, "刑事判決", null, new PartialDate(2025, 11, 1), "刑事判決\n張文華本院受理案件。");
        SourceProfile Listed(string key, string[] names) => new(ProfileKey.Of(key), null, names, [], [], [], [], [], [], [], null, [], []);
        var sanction = Listed("DJ:000002", ["張文華", "Chang Wen-hua"]) with { Notes = new("Profile: 張文華列入名冊。", "DJ:000002", [new("Profile", "張文華列入名冊。")]) };
        var pop = new FunnelPopulation([Listed("DJ:000001", ["張文華"]), sanction, Listed("DJ:000003", ["張文華"])], [],
            News: new Dictionary<string, IReadOnlyList<NewsItem>> { ["DJ:000001"] = [Item("000001")], ["DJ:000003"] = [Item("000003")] },
            Attachments: new Dictionary<string, (string, CandidateRow?)> { ["DJ:000001"] = ("Court", null), ["DJ:000002"] = ("Sanction", null), ["DJ:000003"] = ("News", null) },
            Facts: new Dictionary<string, PersonFacts>
            {
                ["DJ:000001"] = new(new(1980, 5, 20), true, false),
                ["DJ:000002"] = new(new(1970, 3, 3), true, true),
                ["DJ:000003"] = new(new(1980, 5, 20), true, null)
            });
        var always = new FsTextKind(new Dictionary<string, double> { ["Court"] = 1, ["Sanction"] = 1 }, "fixture");
        var settings = new FsTextSettings(new Dictionary<string, FsTextKind>
        {
            ["newsGender"] = always,
            ["newsAge"] = always with { Rates = new Dictionary<string, double> { ["News"] = 1 } },
            ["newsBirthDate"] = always,
            ["notesBirthYear"] = always,
            ["notesEvent"] = always
        }, new(new Dictionary<string, string>(), new Dictionary<string, double> { ["none"] = 0 }, "fixture", "none"));
        var stats = new FsTextStats();
        var written = Apply(pop, 7, settings, 0, stats);
        var again = Apply(pop, 7, settings, 0, new FsTextStats());
        if (!written.News!["DJ:000001"][0].Text.EndsWith("張文華（男，民國69年5月20日生）。", StringComparison.Ordinal) ||
            !written.News["DJ:000003"][0].Text.EndsWith("張文華（45歲）。", StringComparison.Ordinal) ||
            written.Profiles[1].Notes?.Raw.Contains("Chang Wen-hua was born in 1970.", StringComparison.Ordinal) != true ||
            written.News["DJ:000001"][0].Text != again.News!["DJ:000001"][0].Text || written.Profiles[1].Notes!.Raw != again.Profiles[1].Notes!.Raw ||
            FsTextSettings.Kinds.Any(k => stats.Kinds[k] is not { Generated: 1, Read: 1 }) ||
            stats.ProfilesWithText != 3)
            throw new InvalidDataException("Generated text must be written for the Profile's own person, reproducibly, and read back by the product.");
    }
}
