using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Integration.IdentityAdjudication;

/// <summary>What holds over every combination of a person pair's values, whatever rule decides it
/// (identity-rules.md#outcomes, #what-decides-and-what-does-not).</summary>
[Integration(typeof(IdentityDecisionPolicy))]
public class EvidenceOrderTests
{
    // Best to worst for "the same person"; a value outside its axis's order (null) is compared with no other.
    private static readonly string[] Names = ["same", "similar", "other"];
    private static readonly string[] Fields = ["agrees", "missing", "differs"];
    private static readonly string[] ProfileBirths = ["agrees", "missing", "differs", "within two years", "1 January", "scattered"];
    private const int OrderedValues = 3;

    private enum CustomerBirth { Full, YearOnly, Missing }

    private enum Beside { Nothing, DeathFlagAgainstDate, NotesBirthFar, NewsBirthFar, NewsBirthAgrees }

    private sealed record Pair(string DocumentType, Beside Beside, CustomerBirth CustomerBirth, int Name, int Gender, int ProfileBirth, int Nationality, int Document, int NewsAge)
    {
        public bool NothingDiffers => Name == 0 && Gender < 2 && ProfileBirth < 2 && Nationality < 2 && Document < 2 && NewsAge < 2;

        public IEnumerable<Pair> Worse() =>
            [.. Steps(Name, n => this with { Name = n }), .. Steps(Gender, n => this with { Gender = n }), .. Steps(ProfileBirth, n => this with { ProfileBirth = n }),
             .. Steps(Nationality, n => this with { Nationality = n }), .. Steps(Document, n => this with { Document = n }), .. Steps(NewsAge, n => this with { NewsAge = n })];

        private static IEnumerable<Pair> Steps(int from, Func<int, Pair> to) => Enumerable.Range(from + 1, Math.Max(0, OrderedValues - 1 - from)).Select(to);

        public override string ToString() =>
            $"{DocumentType}, beside: {Beside}, customer DOB {CustomerBirth}, name {Names[Name]}, gender {Fields[Gender]}, profile DOB {ProfileBirths[ProfileBirth]}, nationality {Fields[Nationality]}, document {Fields[Document]}, news age {Fields[NewsAge]}";
    }

    private static readonly Lazy<Dictionary<Pair, IdentityResult>> Decided = new(() =>
        (from type in new[] { "TW_NATIONAL_ID", "PASSPORT" }
         from beside in Enum.GetValues<Beside>()
         from customerBirth in Enum.GetValues<CustomerBirth>()
         from name in Enumerable.Range(0, Names.Length)
         from gender in Enumerable.Range(0, Fields.Length)
         from birth in Enumerable.Range(0, ProfileBirths.Length)
         from nationality in Enumerable.Range(0, Fields.Length)
         from document in Enumerable.Range(0, Fields.Length)
         from age in Enumerable.Range(0, Fields.Length)
         select new Pair(type, beside, customerBirth, name, gender, birth, nationality, document, age))
        .AsParallel().Select(p => (Pair: p, Result: Decide(p))).ToDictionary(x => x.Pair, x => x.Result));

    // A value that turns missing, or from missing to differing, never brings the decision nearer "the same person".
    [Fact]
    public void Worse_evidence_never_brings_the_decision_nearer_a_match()
    {
        var steps = Decided.Value.SelectMany(x => x.Key.Worse().Select(w => (Better: x.Key, Worse: w))).ToList();
        var broken = steps.FirstOrDefault(s => Nearness(Decided.Value[s.Worse]) > Nearness(Decided.Value[s.Better]));
        Assert.True(broken.Better is null, broken.Better is null ? "" : $"{broken.Better}: {Said(broken.Better)}; {broken.Worse}: {Said(broken.Worse)}");
        Assert.Equal((43740, 240570), (Decided.Value.Count, steps.Count));
    }

    // identity-rules.md#hard-conflict-gate and #strong-counter-evidence: a differing document, a pending conflict (a passport) too, bars a MATCH.
    [Fact]
    public void A_pair_with_a_conflict_is_never_a_match() =>
        None(p => p.Gender == 2 || (p.CustomerBirth == CustomerBirth.Full && p.ProfileBirth == 2) || p.Document == 2, IdentityDecision.Match);

    // Names, genders and nationalities are shared by many people.
    [Fact]
    public void Name_gender_and_nationality_alone_are_never_a_match() =>
        None(p => p.Document != 0 && p.Beside != Beside.NewsBirthAgrees && (p.CustomerBirth != CustomerBirth.Full || p.ProfileBirth is 1 or 2), IdentityDecision.Match);

    // identity-rules.md#outcomes: a missing value never counts against a pair.
    [Fact]
    public void A_pair_with_nothing_against_it_is_never_a_no_match() =>
        None(p => p.NothingDiffers && p.Beside is Beside.Nothing or Beside.NewsBirthAgrees, IdentityDecision.NoMatch);

    [Fact]
    public void A_differing_name_alone_is_never_a_no_match() =>
        None(p => (p with { Name = 0 }).NothingDiffers && p.Beside is Beside.Nothing, IdentityDecision.NoMatch);

    private static void None(Func<Pair, bool> of, IdentityDecision decision)
    {
        var pairs = Decided.Value.Keys.Where(of).ToList();
        Assert.NotEmpty(pairs);
        var broken = pairs.Find(p => Decided.Value[p].Decision == decision);
        Assert.True(broken is null, broken is null ? "" : $"{broken}: {Said(broken)}");
    }

    private static string Said(Pair p) => $"{Decided.Value[p].Decision} [{string.Join(", ", Decided.Value[p].ReasonCodes)}]";

    private static int Nearness(IdentityResult r) => r.Decision switch
    {
        IdentityDecision.NoMatch => 0,
        IdentityDecision.Review => 1,
        IdentityDecision.ProbableMatch => 2,
        _ => 3,
    };

    private static IdentityResult Decide(Pair c)
    {
        var name = c.Name switch { 0 => "張文華", 1 => "張文樺", _ => "李大明" };
        var passport = c.DocumentType == "PASSPORT";
        Document Numbered(bool own) => passport ? new("PASSPORT", own ? "P1234567" : "P7654321", "TW") : new("TW_NATIONAL_ID", own ? "A123456789" : "A124556788");
        PartialDate? customerBirth = c.CustomerBirth switch { CustomerBirth.Full => new(1980, 5, 20), CustomerBirth.YearOnly => new(1980), _ => null };
        IReadOnlyList<PartialDate> births = c.ProfileBirth switch
        {
            0 => [new(1980, 5, 20)],
            2 => [new(1950, 3, 4)],
            3 => [new(1979, 5, 20)],
            4 => [new(1980, 1, 1)],
            5 => [new(1980, 5, 20), new(1950, 3, 4)],
            _ => [],
        };
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, customerBirth, ["TW"], Numbered(own: true), null, null, null, [], []);
        var notes = $"{name} was born on 12 March 1950.";
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), c.Gender switch { 0 => Gender.Male, 2 => Gender.Female, _ => null }, [name], births,
            c.Nationality switch { 0 => ["TW"], 2 => ["JP"], _ => [] }, [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [],
            c.Document == 1 ? null : [Numbered(own: c.Document == 0)],
            DateOfDeath: c.Beside == Beside.DeathFlagAgainstDate ? new PartialDate(2010, 1, 2) : null, Deceased: c.Beside == Beside.DeathFlagAgainstDate ? false : null,
            Notes: c.Beside != Beside.NotesBirthFar ? null : new ProfileNotes($"Last Reviewed Date: 14-Sep-2026 Profile: {notes}", "名單資料_1.txt:20",
                [new ProfileNotePart("Last Reviewed Date", "14-Sep-2026"), new ProfileNotePart("Profile", notes)]));
        string?[] stated = [c.NewsAge switch { 0 => "39歲", 2 => "69歲", _ => null }, c.Beside switch { Beside.NewsBirthFar => "1950年3月4日生", Beside.NewsBirthAgrees => "1980年5月20日生", _ => null }];
        var text = string.Join("，", stated.OfType<string>());
        IReadOnlyList<NewsItem> news = text.Length == 0 ? [] : [new NewsItem(new("1"), "DOC1", "標題", "某報", new PartialDate(2020, 1, 1), $"{name}（{text}）涉嫌詐欺。")];
        return IdentityDecisionPolicy.Decide(s, p, news, new DateOnly(2026, 12, 3));
    }
}
