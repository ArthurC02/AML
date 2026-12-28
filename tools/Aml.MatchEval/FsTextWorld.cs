using System.Globalization;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.MatchEval;

internal static partial class FsTextWorld
{
    private static readonly int[] Slips = [1, -1, 10, -10];

    private sealed record Person(DateOnly? Birth, bool? Female);
    private sealed record ProbeTarget(ScreenedSubject Subject, SourceProfile Profile, NewsItem Item, DateOnly AsOf);
    private sealed record NewsClause(SourceProfile Profile, Person Person, DateOnly At, bool Misattributed);
    private sealed record Context(FsTextSettings Settings, double ErrorRate, FsTextStats Stats, DateOnly AsOf,
        DateOnly First, DateOnly Last, double FemaleChance);

    private sealed record ProfileDraws(double NewsGender, double NewsBirthOrAge, double NotesBirthYear, double NotesEvent,
        double NewsMisattributed, double NotesBirthMisattributed, double NotesEventMisattributed,
        double NewsGenderWrong, double NewsBirthOrAgeWrong, double NotesBirthWrong, double NotesEventWrong,
        double NewsBirthSlip, double NotesBirthSlip, double NotesEventSlip,
        double OtherFemale, double OtherBirth, double OwnEventYear, double OtherEventYear)
    {
        internal static ProfileDraws Next(Random rng) => new(
            rng.NextDouble(), rng.NextDouble(), rng.NextDouble(), rng.NextDouble(),
            rng.NextDouble(), rng.NextDouble(), rng.NextDouble(),
            rng.NextDouble(), rng.NextDouble(), rng.NextDouble(), rng.NextDouble(),
            rng.NextDouble(), rng.NextDouble(), rng.NextDouble(),
            rng.NextDouble(), rng.NextDouble(), rng.NextDouble(), rng.NextDouble());
    }

    internal static Func<FunnelPopulation, FunnelPopulation> For(int seed, FsTextSettings settings, double errorRate, FsTextStats stats) =>
        population => Apply(population, seed, settings, errorRate, stats);

    internal static FunnelPopulation Apply(FunnelPopulation pop, int seed, FsTextSettings settings, double errorRate, FsTextStats stats)
    {
        var table = WorldComposition.Load(null);
        var context = new Context(settings, errorRate, stats, pop.AnalysisDate,
            new(table["firstYear"]!.GetValue<int>(), 1, 1),
            new(table["lastYear"]!.GetValue<int>(), 12, 31),
            table["femaleChance"]!.GetValue<double>());
        var rng = new Random(seed ^ 0x110);
        var news = pop.News?.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal) ?? [];
        var profiles = new List<SourceProfile>(pop.Profiles.Count);
        foreach (var original in pop.Profiles)
            profiles.Add(new ProfileTextWriter(pop, original, context, ProfileDraws.Next(rng), news).Apply());
        return pop with { Profiles = profiles, News = news };
    }

    private sealed class ProfileTextWriter
    {
        private readonly SourceProfile original;
        private readonly Context ctx;
        private readonly ProfileDraws draws;
        private readonly Dictionary<string, IReadOnlyList<NewsItem>> news;
        private readonly string key;
        private readonly string list;
        private readonly Person own;
        private readonly Person other;

        internal ProfileTextWriter(FunnelPopulation pop, SourceProfile profile, Context ctx, ProfileDraws draws,
            Dictionary<string, IReadOnlyList<NewsItem>> news)
        {
            original = profile;
            this.ctx = ctx;
            this.draws = draws;
            this.news = news;
            key = profile.ProfileKey.ToString();
            list = pop.Attachments![key].List;
            var facts = pop.Facts![key];
            own = new Person(facts.Birth, facts.Female);
            other = new Person(DateOnly.FromDayNumber(ctx.First.DayNumber + (int)(draws.OtherBirth * (ctx.Last.DayNumber - ctx.First.DayNumber + 1))), draws.OtherFemale < ctx.FemaleChance);
        }

        internal SourceProfile Apply()
        {
            ctx.Stats.Profiles++;
            var p = original;
            bool generated = TryAddNewsText(p);
            if (TryAddNotesText(ref p)) generated = true;
            if (generated) ctx.Stats.ProfilesWithText++;
            return p;
        }

        private bool TryAddNewsText(SourceProfile p)
        {
            if (!news.TryGetValue(key, out var items) || items.Count == 0 || items[0].PublishedOn is not { Precision: DatePrecision.Day } on)
                return false;
            bool misattributed = draws.NewsMisattributed < ctx.ErrorRate;
            var person = misattributed ? other : own;
            var at = new DateOnly(on.Year, on.Month!.Value, on.Day!.Value);
            List<string> parts = [];
            List<Action<NewsItem>> probes = [];
            var clause = new NewsClause(p, person, at, misattributed);
            AddNewsGender(clause, parts, probes);
            AddNewsBirthOrAge(clause, parts, probes);
            if (parts.Count == 0) return false;
            var name = p.Names.Count > 0 ? p.Names[0] : "當事人";
            var item = items[0] with { Text = items[0].Text + "\n" + name + "（" + string.Join("，", parts) + "）。" };
            news[key] = [item, .. items.Skip(1)];
            foreach (var probe in probes) probe(item);
            return true;
        }

        private void AddNewsGender(NewsClause clause, List<string> parts, List<Action<NewsItem>> probes)
        {
            if (draws.NewsGender >= ctx.Settings.Rate("newsGender", list) || clause.Person.Female is not { } female) return;
            bool wrong = draws.NewsGenderWrong < ctx.ErrorRate;
            bool written = wrong ? !female : female;
            parts.Add(written ? "女" : "男");
            var tally = Count(ctx.Stats, "newsGender", clause.Misattributed, wrong, false);
            probes.Add(item => Probe(tally, new(Subject(clause.Profile, written ? Gender.Female : Gender.Male, null), clause.Profile, item, ctx.AsOf), "STATED_GENDER:AGREES"));
        }

        private void AddNewsBirthOrAge(NewsClause clause, List<string> parts, List<Action<NewsItem>> probes)
        {
            double birthRate = ctx.Settings.Rate("newsBirthDate", list), ageRate = ctx.Settings.Rate("newsAge", list);
            if (clause.Person.Birth is not { } b || draws.NewsBirthOrAge >= birthRate + ageRate) return;
            bool wrong = draws.NewsBirthOrAgeWrong < ctx.ErrorRate;
            int slip = wrong ? Slips[(int)(draws.NewsBirthSlip * Slips.Length)] : 0;
            if (draws.NewsBirthOrAge < birthRate)
            {
                int year = b.Year + slip;
                var written = new DateOnly(year, b.Month, b.Month == 2 && b.Day == 29 && !DateTime.IsLeapYear(year) ? 28 : b.Day);
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"民國{year - 1911}年{written.Month}月{written.Day}日生"));
                var tally = Count(ctx.Stats, "newsBirthDate", clause.Misattributed, false, wrong);
                probes.Add(item => Probe(tally, new(Subject(clause.Profile, null, Day(written)), clause.Profile, item, ctx.AsOf), "STATED_BIRTH_DATE:AGREES"));
                return;
            }
            int age = AgeAt(b, clause.At) + slip;
            if (age <= 0) return;
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{age}歲"));
            var ageTally = Count(ctx.Stats, "newsAge", clause.Misattributed, false, wrong);
            probes.Add(item => Probe(ageTally, new(Subject(clause.Profile, null, Day(clause.At.AddYears(-age).AddMonths(-6))), clause.Profile, item, ctx.AsOf), "STATED_AGE:AGREES"));
        }

        private bool TryAddNotesText(ref SourceProfile p)
        {
            if (p.Notes is not { } notes) return false;
            var latin = p.Names.FirstOrDefault(n => n.Any(char.IsAsciiLetter));
            List<string> sentences = [];
            TryAddNotesBirthYear(p, latin, sentences);
            TryAddNotesEvent(p, latin, sentences);
            if (sentences.Count == 0) return false;
            var english = string.Join(" ", sentences);
            List<ProfileNotePart> parts = notes.Parts.Any(x => x.Label == "Profile")
                ? notes.Parts.Select(x => x.Label == "Profile" ? x with { Text = x.Text + " " + english } : x).ToList()
                : [.. notes.Parts, new ProfileNotePart("Profile", english)];
            p = p with { Notes = notes with { Raw = notes.Raw + " " + english, Parts = parts } };
            return true;
        }

        private void TryAddNotesBirthYear(SourceProfile p, string? latin, List<string> sentences)
        {
            if (draws.NotesBirthYear >= ctx.Settings.Rate("notesBirthYear", list)) return;
            bool misattributed = draws.NotesBirthMisattributed < ctx.ErrorRate;
            if ((misattributed ? other : own).Birth is not { } b) return;
            if (latin is null) { ctx.Stats.Kinds["notesBirthYear"].SkippedNoLatinName++; return; }
            bool wrong = draws.NotesBirthWrong < ctx.ErrorRate;
            int year = b.Year + (wrong ? Slips[(int)(draws.NotesBirthSlip * Slips.Length)] : 0);
            var sentence = string.Create(CultureInfo.InvariantCulture, $"{latin} was born in {year}.");
            sentences.Add(sentence);
            var tally = Count(ctx.Stats, "notesBirthYear", misattributed, false, wrong);
            var result = Decide(Subject(p, null, new PartialDate(year + 5, 6, 15)), Alone(p, sentence), [], ctx.AsOf);
            if (result.ReasonCodes.Contains(ReasonCodes.NotesBirthDateConflict)) tally.Read++;
        }

        private void TryAddNotesEvent(SourceProfile p, string? latin, List<string> sentences)
        {
            if (draws.NotesEvent >= ctx.Settings.Rate("notesEvent", list)) return;
            bool misattributed = draws.NotesEventMisattributed < ctx.ErrorRate;
            if ((misattributed ? other : own).Birth is not { } b || b.Year + 18 > ctx.AsOf.Year - 1) return;
            if (latin is null) { ctx.Stats.Kinds["notesEvent"].SkippedNoLatinName++; return; }
            bool wrong = draws.NotesEventWrong < ctx.ErrorRate;
            int from = b.Year + 18, span = ctx.AsOf.Year - 1 - from + 1;
            int year = from + (int)((misattributed ? draws.OtherEventYear : draws.OwnEventYear) * span) + (wrong ? Slips[(int)(draws.NotesEventSlip * Slips.Length)] : 0);
            var sentence = string.Create(CultureInfo.InvariantCulture, $"{latin} was fined in {year}.");
            sentences.Add(sentence);
            var tally = Count(ctx.Stats, "notesEvent", misattributed, false, wrong);
            var result = Decide(Subject(p, null, new PartialDate(year + 1, 1, 1)), Alone(p, sentence), [], ctx.AsOf);
            if (result.MatchWeight?.Terms.Any(t => t.Level == "TEMPORAL_ROLE:AGE_IMPLAUSIBLE") == true) tally.Read++;
        }
    }

    private static FsTextStats.Tally Count(FsTextStats stats, string kind, bool misattributed, bool wrongWord, bool wrongYear)
    {
        var tally = stats.Kinds[kind];
        tally.Generated++;
        if (misattributed) tally.Misattributed++;
        if (wrongWord) tally.WrongGenderWord++;
        if (wrongYear) tally.WrongYear++;
        return tally;
    }

    private static int AgeAt(DateOnly birth, DateOnly on) => on.Year - birth.Year - (on < birth.AddYears(on.Year - birth.Year) ? 1 : 0);

    private static PartialDate Day(DateOnly d) => new(d.Year, d.Month, d.Day);

    private static ScreenedSubject Subject(SourceProfile p, Gender? gender, PartialDate? birth) =>
        new(SubjectRole.Customer, null, [p.Names.Count > 0 ? p.Names[0] : "當事人"], gender, birth, [], null, null, null, null, [], []);

    private static SourceProfile Bare(SourceProfile p) => p with { Gender = null, DatesOfBirth = [], Roles = [], Notes = null, Identifications = [] };

    private static SourceProfile Alone(SourceProfile p, string sentence) =>
        Bare(p) with { Notes = new("Profile: " + sentence, p.ProfileKey.ToString(), [new("Profile", sentence)]) };

    private static IdentityResult Decide(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly asOf) =>
        IdentityDecisionPolicy.Decide(new(s, p, news, asOf), IdentityRules.Default);

    private static void Probe(FsTextStats.Tally tally, ProbeTarget target, string level)
    {
        if (Decide(target.Subject, Bare(target.Profile), [target.Item], target.AsOf).MatchWeight?.Terms.Any(t => t.Level == level && t.Restates is null) == true) tally.Read++;
    }
}
