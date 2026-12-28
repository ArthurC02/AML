using Aml.Core.Cases.Codes;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.PartiesAndLists.NameStatistics;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(DirectNameBirthMatch))]
public class DirectNameBirthMatchTests
{
    private const string Rule = "DIRECT_NAME_BIRTH_MATCH";
    private const string Row4 = "CONSISTENT_AT_AVAILABLE_PRECISION";
    private const string Row5 = "PARTIAL_SUPPORT_ONLY";
    private const string Row6 = "NO_NON_PREREQUISITE_SUPPORT";
    private const string GenderConflict = "GENDER_CONFLICT";
    private const string SourceQualityDowngrade = "SOURCE_QUALITY_DOWNGRADE";
    private const string DocumentIdentityConflict = "DOCUMENT_IDENTITY_CONFLICT";
    private const string AgeDifferenceAtReport = "AGE_DIFFERENCE_AT_REPORT";
    private const string NonPersonSubjectReview = "NON_PERSON_SUBJECT_REVIEW";
    private const string Han = "阮彥澄";
    private const string Roman = "Juan Yen-Cheng";
    private const string MatchNote = "依 TW 姓名統計，讀法 阮＋彥澄：姓氏 49,289 人，名字在前 100 名外（以 4,094 人計），估計同名同姓 43.2 人，上限 100";
    private const string CommonNote = "依 TW 姓名統計，讀法 張＋文華：姓氏 1,239,880 人，名字 4,305 人，估計同名同姓 1,141.8 人，上限 100";
    private const string FullNameNote = "依 TW 姓名統計，全名「陳怡君」在同性別常見姓名表內";

    private static readonly ScreenedSubject S = Customer(Han, Roman);
    private static readonly SourceProfile P = Listed(Roman, Han) with { DatesOfBirth = [Born] };

    private static (string, ScreenedSubject, SourceProfile, string, string?) BothNamed(string pair, string name, string first, string? note = null, Gender gender = Gender.Male) =>
        (pair, S with { Names = [name], Gender = gender }, P with { Names = [name], Gender = gender }, first, note);

    private static (string, ScreenedSubject, SourceProfile, string, string?) BothBorn(string pair, PartialDate born, string first, string? note = null) =>
        (pair, S with { DateOfBirth = born }, P with { DatesOfBirth = [born] }, first, note);

    private static (string, ScreenedSubject, SourceProfile, string, string?)[] Names() =>
    [
        ("all hold", S, P, Rule, MatchNote),
        BothNamed("romanised names only", Roman, Row4),
        ("Han names PARTIAL", S with { Names = [Han] }, P with { Names = ["阮彥誠"] }, Row5, null),
        ("a Han name against a Latin-only Profile name", S with { Names = [Han] }, P with { Names = [Roman] }, Row5, null),
        ("masked Profile name", S with { Names = [Han] }, P with { Names = ["阮○澄"] }, Row5, null),
        ("common name", S with { Names = ["張文華", "Chang Wen-Hua"] }, P with { Names = ["Chang Wen-Hua", "張文華"] }, Row4, CommonNote),
        ("two agreeing names, one common", S with { Names = [Han, "張文華"] }, P with { Names = [Han, "張文華"] }, Row4, CommonNote),
        BothNamed("a space inside the name on both sides", "怡君 陳", Row4, gender: Gender.Female),
        ("the surname moved to the other end", S with { Names = ["華 阮彥"] }, P with { Names = ["阮彥 華"] }, Row4, null),
        BothNamed("a full-table name as written", "陳怡君", Row4, FullNameNote, Gender.Female),
        BothNamed("a one-character name", "阮", Row4, "依 TW 姓名統計，姓名無法分出姓與名，無法估計"),
        BothNamed("five characters, a compound surname before a common full name", "歐陽陳怡君", Row4, FullNameNote, Gender.Female),
        BothNamed("five characters, a married surname before a compound surname", "阮歐陽淑芬", Row4,
            "依 TW 姓名統計，讀法 歐陽＋淑芬：姓氏在前 100 名外（以 15,329 人計），名字 31,879 人，估計同名同姓 104.5 人，上限 100", Gender.Female),
        BothNamed("a name with a compatibility ideograph", "﨑彥澄", Rule,
            "依 TW 姓名統計，讀法 﨑＋彥澄：姓氏在前 100 名外（以 15,329 人計），名字在前 100 名外（以 4,094 人計），估計同名同姓 13.4 人，上限 100"),
    ];

    private static (string, ScreenedSubject, SourceProfile, string, string?)[] BirthDates() =>
    [
        ("customer birth year only", S with { DateOfBirth = new(1980) }, P, Row4, null),
        ("Profile birth year only", S, P with { DatesOfBirth = [new(1980)] }, Row4, null),
        ("two Profile birth dates, one agrees", S, P with { DatesOfBirth = [Born, new(1955, 1, 2)] }, Row6, null),
        ("the same Profile birth date twice", S, P with { DatesOfBirth = [Born, Born] }, Rule, MatchNote),
        ("an unparseable Profile birth date beside the agreeing one", S, P with { Findings = Found.Of("UNPARSEABLE:Date of Birth") }, Row4, null),
        BothBorn("born on 1 January on both sides", new(1980, 1, 1), Row4),
        BothBorn("born on 2 January on both sides", new(1980, 1, 2), Rule, MatchNote),
        ("birth dates differ by a day", S, P with { DatesOfBirth = [new(1980, 5, 21)] }, Row4, null),
        ("Profile birth date 11 years off on the same day", S, P with { DatesOfBirth = [new(1969, 5, 20)] }, Row6, null),
        ("a sentinel Profile birth date beside the agreeing one", S, P with { DatesOfBirth = [Born, new(1900, 1, 1)] }, Row4, null),
        ("a Profile birth date after the analysis date beside the agreeing one", S, P with { DatesOfBirth = [Born, new(2030, 5, 20)] }, Row4, null),
        ("an unparseable customer birth date finding", S with { Findings = Found.Of("UNPARSEABLE:出生日期") }, P, Row4, null),
    ];

    private static (string, ScreenedSubject, SourceProfile, string, string?)[] GenderAndNationality() =>
    [
        ("no customer gender", S with { Gender = null }, P, Row5, null),
        ("no Profile gender", S, P with { Gender = null }, Row5, null),
        ("genders differ", S, P with { Gender = Gender.Female }, GenderConflict, null),
        ("no customer nationality", S with { Nationalities = [] }, P, Row5, null),
        ("customer nationality not TW", S with { Nationalities = ["JP"] }, P, Row5, null),
        ("customer nationality TW and another", S with { Nationalities = ["TW", "US"] }, P, Row4, null),
        ("Profile without TW", S, P with { Citizenship = ["JP"] }, Row5, null),
        ("Profile without nationality", S, P with { Citizenship = [] }, Row5, null),
        ("an ambiguous second customer nationality", S with { Findings = Found.Of("AMBIGUOUS:國籍 2") }, P, Row4, null),
        ("an ambiguous Profile citizenship", S, P with { Findings = Found.Of("AMBIGUOUS:Citizenship") }, Row4, null),
        ("a Profile citizenship of NO beside TW", S, P with { Citizenship = ["NO", "TW"] }, Rule, MatchNote),
        ("a customer nationality that is no country", S with { Nationalities = ["TW", "MarsRepublic"] }, P, Row4, null),
        ("a Profile citizenship partly no country", S, P with { Citizenship = ["TW / MarsRepublic"] }, Row4, null),
    ];

    private static (string, ScreenedSubject, SourceProfile, string, string?)[] OtherEvidence() =>
    [
        ("an uncertain document", S with { Identification = NationalId },
            P with { Identifications = [NationalId with { Number = "A124556788" }], OtherIdentifiers = [new OtherIdentifier("Ref", NationalId.Number)] }, Row5, null),
        ("contradictory Profile national IDs", S, P with { Identifications = [NationalId, NationalId with { Number = "A124556788" }] }, SourceQualityDowngrade, null),
        ("documents differ", S with { Identification = Passport }, P with { Identifications = [Passport with { Number = "P00654321" }] }, DocumentIdentityConflict, null),
        ("death before account opening", S with { AccountOpenedOn = new(2015, 3, 2) }, P with { DateOfDeath = new(2010, 6, 1) }, Row4, null),
        ("model-read Profile", S, P with { Findings = [Finding.ModelRead] }, Row4, null),
        ("legal-person customer", S with { PartyType = "法人" }, P, Row4, null),
        ("entity record", S, P with { RecordType = "Company" }, NonPersonSubjectReview, null),
    ];

    public static TheoryData<string, ScreenedSubject, SourceProfile, string, string?> Pairs() => [.. Names(), .. BirthDates(), .. GenderAndNationality(), .. OtherEvidence()];

    private static (IdentityDecision Decision, int? Row) Of(string first) => first switch
    {
        Rule => (Match, null),
        Row4 => (ProbableMatch, Stage3Rows.ConsistentAtPrecision),
        Row5 => (Review, Stage3Rows.PartialSupport),
        Row6 => (Review, Stage3Rows.NoSupport),
        DocumentIdentityConflict or AgeDifferenceAtReport => (Review, Stage3Rows.Conflict),
        _ => (Review, null),
    };

    [Theory]
    [MemberData(nameof(Pairs))]
    public void The_rule_concludes_only_when_every_condition_holds(string pair, ScreenedSubject s, SourceProfile p, string first, string? note)
    {
        var r = IdentityDecisionPolicy.Decide(s, p, [], TestDates.AsOf, new(matchWeight: NoThresholds));
        Assert.Equal((pair, Of(first), first == GenderConflict ? first : null, first), (pair, (r.Decision, r.Stage3Row), r.HardConflict, r.ReasonCodes[0]));
        Assert.All(r.ReasonCodes, c => Assert.Equal(CodeCatalog.Key(c), c));
        Assert.Equal(first == Rule ? [Rule] : [], r.ReasonCodes.Where(c => first == Rule || c == Rule));
        Assert.Equal(note is not null && first != Rule, r.ReasonCodes.Contains(DirectNameBirthMatch.CommonName));
        Assert.Equal(note, r.Evidence.GetValueOrDefault(EvidenceGroup.Name)?.Note);
    }

    [Theory]
    [InlineData("阮彥澄（1950年3月12日生）", Row4)]
    [InlineData("阮彥澄（女）", Row4)]
    [InlineData("阮彥澄（70歲）", AgeDifferenceAtReport)]
    public void A_differing_value_in_the_news_blocks_the_rule(string text, string first)
    {
        var r = IdentityDecisionPolicy.Decide(S, P, [News(text)], TestDates.AsOf, new(matchWeight: NoThresholds));
        Assert.Equal((Of(first), null, first), ((r.Decision, r.Stage3Row), r.HardConflict, r.ReasonCodes[0]));
        Assert.DoesNotContain(Rule, r.ReasonCodes);
    }

    [Fact]
    public void The_configured_limit_decides_whether_the_name_is_common()
    {
        var r = IdentityDecisionPolicy.Decide(S, P, [], rules: new(NameFrequencyPolicy.Default.With(CountryCode.Taiwan, new NameFrequencySettings(5, 40)), NoThresholds));
        Assert.Equal(Of(Row4), (r.Decision, r.Stage3Row));
        Assert.Contains(DirectNameBirthMatch.CommonName, r.ReasonCodes);
        Assert.Equal(MatchNote.Replace("上限 100", "上限 40", StringComparison.Ordinal), r.Evidence[EvidenceGroup.Name].Note);
    }

    private static readonly NameFrequencyCountry Invented = new(
        new NameFrequencyProfile(CountryCode.Of("AQ")!,
            Qualifies: n => n.Contains(' ', StringComparison.Ordinal) && n.All(c => char.IsAsciiLetter(c) || c == ' '),
            Agree: (a, b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase),
            Readings: n => n.Split(' ') switch
            {
                [var given, var surname] => [(surname, given)],
                [var first, .., var surname] t => [(surname, string.Join(' ', t[..^1])), (surname, first)],
                _ => [],
            },
            Join: (surname, given) => $"{given} {surname}",
            Source: "test-only",
            Lines: () => ["SURNAME\t\tTane\t500", "SURNAME\t\tKereama\t20", "GIVEN\tM\tAroha\t300", "GIVEN\tM\tNiko\t10", "FULL\tM\tWiremu Tane\t50"],
            Population: 10_000,
            GivenTable: _ => "GIVEN"),
        new NameFrequencySettings(1, 10));

    [Theory]
    [InlineData("Niko Kereama", true, "讀法 Kereama＋Niko：姓氏 20 人，名字 10 人，估計同名同姓 0.0 人，上限 10")]
    [InlineData("Rawiri Kereama", true, "讀法 Kereama＋Rawiri：姓氏 20 人，名字在前 2 名外（以 10 人計），估計同名同姓 0.0 人，上限 10")]
    [InlineData("Aroha Tane", false, "讀法 Tane＋Aroha：姓氏 500 人，名字 300 人，估計同名同姓 15.0 人，上限 10")]
    [InlineData("Wiremu Tane", false, "全名「WIREMUTANE」在同性別常見姓名表內")]
    [InlineData("Wiremu Hemi Tane", false, "全名「WIREMUTANE」在同性別常見姓名表內")]
    public void A_new_country_is_one_profile_and_its_tables(string name, bool match, string note)
    {
        var (s, p) = (S with { Names = [name], Nationalities = ["AQ"] }, P with { Names = [name], Citizenship = ["AQ"] });
        var r = IdentityDecisionPolicy.Decide(s, p, [], rules: new(NameFrequencyPolicy.Default.With(Invented)));
        Assert.Equal((match ? Match : ProbableMatch, "依 AQ 姓名統計，" + note), (r.Decision, r.Evidence[EvidenceGroup.Name].Note));
        Assert.Contains(match ? Rule : DirectNameBirthMatch.CommonName, r.ReasonCodes);
        Assert.DoesNotContain(IdentityDecisionPolicy.Decide(s, p).ReasonCodes, c => c is Rule or DirectNameBirthMatch.CommonName);
    }

    [Fact]
    public void An_agreeing_document_reports_the_document_match()
    {
        var r = IdentityDecisionPolicy.Decide(S with { Identification = Passport }, P with { Identifications = [Passport] });
        Assert.Equal(Match, r.Decision);
        Assert.Equal([DirectDocumentMatch.Reason, UniqueIdentifierAgreement], r.ReasonCodes);
    }
}
