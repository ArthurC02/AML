using Aml.Core.Cases.Codes;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.NameStatistics;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>
/// Direct name and birth match (identity-adjudication.md#direct-name-and-birth-match): Han name EXACT, the Profile's one
/// full birth date equal to the customer's, the same gender, both TW, a name not common, nothing against: MATCH. Every
/// other cell keeps the decision the earlier rules and stage 3 give. Invented person: 阮彥澄 / Juan Yen-cheng, male, born
/// 1980-05-20 (surname 49,289 holders, given name outside the tables: 43.2 namesakes); the common one is 張文華. The
/// explanation and the Case view a match leaves: Unit/Cases/DirectNameBirthMatchCaseTests.
/// </summary>
[Unit(typeof(DirectNameBirthMatch))]
public class DirectNameBirthMatchTests
{
    private const string Han = "阮彥澄";
    private const string Roman = "Juan Yen-Cheng";
    private static readonly PartialDate Born = new(1980, 5, 20);
    private static readonly Document Passport = new("PASSPORT", "P00123456", "TW");
    private static readonly Document NationalId = new("TW_NATIONAL_ID", "A123456789");

    // The reason codes stay bare; the numbers are the NAME evidence's note.
    private const string MatchNote = "依 TW 姓名統計，讀法 阮＋彥澄：姓氏 49,289 人，名字在前 100 名外（以 4,094 人計），估計同名同姓 43.2 人，上限 100";
    private const string CommonNote = "依 TW 姓名統計，讀法 張＋文華：姓氏 1,239,880 人，名字 4,305 人，估計同名同姓 1,141.8 人，上限 100";
    private static readonly DateOnly AsOf = new(2026, 12, 2);

    private static ScreenedSubject Customer() =>
        new(SubjectRole.Customer, null, [Han, Roman], Gender.Male, Born, ["TW"], null, null, null, null, [], []);

    private static SourceProfile Profile() =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, [Roman, Han], [Born], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static (ScreenedSubject, SourceProfile) BothBorn(ScreenedSubject s, SourceProfile p, PartialDate born) =>
        (s with { DateOfBirth = born }, p with { DatesOfBirth = [born] });

    private static NewsItem News(string text) => new(new("1"), "DOC1", "標題", "某報", new PartialDate(2026, 3, 1), text);

    // The rule's own cells are decided without the match weight's thresholds, so that a pair the weight would conclude
    // still shows what this rule gives; what the default set adds is in The_default_weight_does_not_conclude_where_the_rule_refused.
    private static readonly FellegiSunterParameters NoThresholds =
        FellegiSunterParameters.Default with { Version = "fs-no-thresholds", NoMatchAtOrBelow = null, MatchAtOrAbove = null };

    [Theory]
    [InlineData("all hold", IdentityDecision.Match, null, null, "DIRECT_NAME_BIRTH_MATCH", MatchNote)]
    [InlineData("romanised names only", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("Han names PARTIAL", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY")]
    [InlineData("masked Profile name", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY")]
    [InlineData("customer birth year only", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("Profile birth year only", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("two Profile birth dates, one agrees", IdentityDecision.Review, 6, null, "NO_NON_PREREQUISITE_SUPPORT")]
    [InlineData("an unparseable Profile birth date beside the agreeing one", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("born on 1 January on both sides", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")] // the likely placeholder of a year
    [InlineData("born on 2 January on both sides", IdentityDecision.Match, null, null, "DIRECT_NAME_BIRTH_MATCH", MatchNote)]
    [InlineData("birth dates differ by a day", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("Profile birth date 11 years off on the same day", IdentityDecision.Review, 6, null, "NO_NON_PREREQUISITE_SUPPORT")] // DOB_CALENDAR_YEAR_PATTERN: no support
    [InlineData("no customer gender", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY")]
    [InlineData("no Profile gender", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY")]
    [InlineData("genders differ", IdentityDecision.Review, null, "GENDER_CONFLICT", "GENDER_CONFLICT")] // the agreeing full DOB (HIGH) downgrades the gate
    [InlineData("no customer nationality", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY")]
    [InlineData("customer nationality not TW", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY")]
    [InlineData("customer nationality TW and another", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("Profile without TW", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY")]
    [InlineData("Profile without nationality", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY")]
    [InlineData("common name", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION", CommonNote)]
    // The name as written: a space inside, or the same characters in another order, is not this rule; a full-table name is common.
    [InlineData("a space inside the name on both sides", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("the surname moved to the other end", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("a full-table name as written", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION", "依 TW 姓名統計，全名「陳怡君」在同性別常見姓名表內")]
    [InlineData("a one-character name", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION", "依 TW 姓名統計，姓名無法分出姓與名，無法估計")]
    [InlineData("two agreeing names, one common", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION", CommonNote)]
    // Birth dates as supplied: one dropped (a sentinel, a date after the analysis date) or a finding on either side keeps the pair out.
    [InlineData("a sentinel Profile birth date beside the agreeing one", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("a Profile birth date after the analysis date beside the agreeing one", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("an unparseable customer birth date finding", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    // A country value that could not be read on either side.
    [InlineData("an ambiguous second customer nationality", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("an ambiguous Profile citizenship", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    // A number the Profile holds elsewhere beside a differing national ID: an uncertain document.
    [InlineData("an uncertain document", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY")]
    // Married names of five characters with a compound surname: read at every position, each is common.
    [InlineData("five characters, a compound surname before a common full name", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION", "依 TW 姓名統計，全名「陳怡君」在同性別常見姓名表內")]
    [InlineData("five characters, a compound surname before another common full name", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION", "依 TW 姓名統計，全名「陳淑芬」在同性別常見姓名表內")]
    [InlineData("five characters, another compound surname before a common full name", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION", "依 TW 姓名統計，全名「陳怡君」在同性別常見姓名表內")]
    [InlineData("five characters, a married surname before a compound surname", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION", "依 TW 姓名統計，讀法 歐陽＋淑芬：姓氏在前 100 名外（以 15,329 人計），名字 31,879 人，估計同名同姓 104.5 人，上限 100")]
    // One date supplied twice is one date.
    [InlineData("the same Profile birth date twice", IdentityDecision.Match, null, null, "DIRECT_NAME_BIRTH_MATCH", MatchNote)]
    // A two-letter code that also reads as a word (NO, Norway) is a country: it does not block the rule.
    [InlineData("a Profile citizenship of NO beside TW", IdentityDecision.Match, null, null, "DIRECT_NAME_BIRTH_MATCH", MatchNote)]
    // A compatibility ideograph that NFKC leaves as it is (﨑 U+FA11) is a Han ideograph.
    [InlineData("a name with a compatibility ideograph", IdentityDecision.Match, null, null, "DIRECT_NAME_BIRTH_MATCH",
        "依 TW 姓名統計，讀法 﨑＋彥澄：姓氏在前 100 名外（以 15,329 人計），名字在前 100 名外（以 4,094 人計），估計同名同姓 13.4 人，上限 100")]
    // A country value that maps to no country, wholly or in part, without a reader finding.
    [InlineData("a customer nationality that is no country", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("a Profile citizenship partly no country", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("death before account opening", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("news birth date differs", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("news gender differs", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("stated age differs", IdentityDecision.Review, 1, null, "AGE_DIFFERENCE_AT_REPORT")]
    [InlineData("stated age in full-width digits differs", IdentityDecision.Review, 1, null, "AGE_DIFFERENCE_AT_REPORT")]
    [InlineData("uncertain stated age differs", IdentityDecision.Review, 1, null, "AGE_DIFFERENCE_AT_REPORT")]
    [InlineData("model-read Profile", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("contradictory Profile national IDs", IdentityDecision.Review, null, null, "SOURCE_QUALITY_DOWNGRADE")]
    [InlineData("documents differ", IdentityDecision.Review, 1, null, "DOCUMENT_IDENTITY_CONFLICT")]
    [InlineData("legal-person customer", IdentityDecision.ProbableMatch, 4, null, "CONSISTENT_AT_AVAILABLE_PRECISION")]
    [InlineData("entity record", IdentityDecision.Review, null, null, "NON_PERSON_SUBJECT_REVIEW")]
    public void The_rule_concludes_only_when_every_condition_holds(string cell, IdentityDecision decision, int? row, string? hard, string first, string? note = null)
    {
        var (s, p) = (Customer(), Profile());
        (s, p) = cell switch
        {
            "all hold" or "news birth date differs" or "news gender differs" or "stated age differs" or "stated age in full-width digits differs" or "uncertain stated age differs" => (s, p),
            "romanised names only" => (s with { Names = [Roman] }, p with { Names = [Roman] }),
            "Han names PARTIAL" => (s with { Names = [Han] }, p with { Names = ["阮彥誠"] }),
            "masked Profile name" => (s with { Names = [Han] }, p with { Names = ["阮○澄"] }),
            "customer birth year only" => (s with { DateOfBirth = new PartialDate(1980) }, p),
            "Profile birth year only" => (s, p with { DatesOfBirth = [new PartialDate(1980)] }),
            "two Profile birth dates, one agrees" => (s, p with { DatesOfBirth = [Born, new PartialDate(1955, 1, 2)] }),
            "an unparseable Profile birth date beside the agreeing one" => (s, p with { Findings = ["UNPARSEABLE:Date of Birth"] }),
            "born on 1 January on both sides" => BothBorn(s, p, new(1980, 1, 1)),
            "born on 2 January on both sides" => BothBorn(s, p, new(1980, 1, 2)),
            "birth dates differ by a day" => (s, p with { DatesOfBirth = [new PartialDate(1980, 5, 21)] }),
            "Profile birth date 11 years off on the same day" => (s, p with { DatesOfBirth = [new PartialDate(1969, 5, 20)] }),
            "no customer gender" => (s with { Gender = null }, p),
            "no Profile gender" => (s, p with { Gender = null }),
            "genders differ" => (s, p with { Gender = Gender.Female }),
            "no customer nationality" => (s with { Nationalities = [] }, p),
            "customer nationality not TW" => (s with { Nationalities = ["JP"] }, p),
            "customer nationality TW and another" => (s with { Nationalities = ["TW", "US"] }, p),
            "Profile without TW" => (s, p with { Citizenship = ["JP"] }),
            "Profile without nationality" => (s, p with { Citizenship = [] }),
            "common name" => (s with { Names = ["張文華", "Chang Wen-Hua"] }, p with { Names = ["Chang Wen-Hua", "張文華"] }),
            "a space inside the name on both sides" => (s with { Names = ["怡君 陳"], Gender = Gender.Female }, p with { Names = ["怡君 陳"], Gender = Gender.Female }),
            "the surname moved to the other end" => (s with { Names = ["華 阮彥"] }, p with { Names = ["阮彥 華"] }),
            "a full-table name as written" => (s with { Names = ["陳怡君"], Gender = Gender.Female }, p with { Names = ["陳怡君"], Gender = Gender.Female }),
            "a one-character name" => (s with { Names = ["阮"] }, p with { Names = ["阮"] }),
            "two agreeing names, one common" => (s with { Names = [Han, "張文華"] }, p with { Names = [Han, "張文華"] }),
            "a sentinel Profile birth date beside the agreeing one" => (s, p with { DatesOfBirth = [Born, new PartialDate(1900, 1, 1)] }),
            "a Profile birth date after the analysis date beside the agreeing one" => (s, p with { DatesOfBirth = [Born, new PartialDate(2030, 5, 20)] }),
            "an unparseable customer birth date finding" => (s with { Findings = ["UNPARSEABLE:出生日期"] }, p),
            "an ambiguous second customer nationality" => (s with { Findings = ["AMBIGUOUS:國籍 2"] }, p),
            "an ambiguous Profile citizenship" => (s, p with { Findings = ["AMBIGUOUS:Citizenship"] }),
            "five characters, a compound surname before a common full name" => (s with { Names = ["歐陽陳怡君"], Gender = Gender.Female }, p with { Names = ["歐陽陳怡君"], Gender = Gender.Female }),
            "five characters, a compound surname before another common full name" => (s with { Names = ["歐陽陳淑芬"], Gender = Gender.Female }, p with { Names = ["歐陽陳淑芬"], Gender = Gender.Female }),
            "five characters, another compound surname before a common full name" => (s with { Names = ["司徒陳怡君"], Gender = Gender.Female }, p with { Names = ["司徒陳怡君"], Gender = Gender.Female }),
            "five characters, a married surname before a compound surname" => (s with { Names = ["阮歐陽淑芬"], Gender = Gender.Female }, p with { Names = ["阮歐陽淑芬"], Gender = Gender.Female }),
            "the same Profile birth date twice" => (s, p with { DatesOfBirth = [Born, Born] }),
            "a Profile citizenship of NO beside TW" => (s, p with { Citizenship = ["NO", "TW"] }),
            "a name with a compatibility ideograph" => (s with { Names = ["﨑彥澄"] }, p with { Names = ["﨑彥澄"] }),
            "a customer nationality that is no country" => (s with { Nationalities = ["TW", "MarsRepublic"] }, p),
            "a Profile citizenship partly no country" => (s, p with { Citizenship = ["TW / MarsRepublic"] }),
            "an uncertain document" => (s with { Document = NationalId },
                p with { Documents = [NationalId with { Number = "A124556788" }], OtherIdentifiers = [new OtherIdentifier("Ref", NationalId.Number)] }),
            "death before account opening" => (s with { AccountOpenedOn = new PartialDate(2015, 3, 2) }, p with { DateOfDeath = new PartialDate(2010, 6, 1) }),
            "model-read Profile" => (s, p with { Findings = [Findings.ModelRead] }),
            "contradictory Profile national IDs" => (s, p with { Documents = [NationalId, NationalId with { Number = "A124556788" }] }),
            "documents differ" => (s with { Document = Passport }, p with { Documents = [Passport with { Number = "P00654321" }] }),
            "legal-person customer" => (s with { PartyType = "法人" }, p),
            "entity record" => (s, p with { RecordType = "Company" }),
            _ => throw new ArgumentOutOfRangeException(nameof(cell), cell, null),
        };
        IReadOnlyList<NewsItem> news = cell switch
        {
            "news birth date differs" => [News($"{Han}（1950年3月12日生）")],
            "news gender differs" => [News($"{Han}（女）")],
            "stated age differs" => [News($"{Han}（70歲）")],
            "stated age in full-width digits differs" => [News($"被告{Han}（７２歲）涉嫌洗錢") with { PublishedOn = new PartialDate(2025, 6, 1) }],
            "uncertain stated age differs" => [News($"72歲的{Han}表示不服判決") with { PublishedOn = new PartialDate(2025, 6, 1) }],
            _ => [],
        };
        var r = IdentityDecisionPolicy.Decide(s, p, news, AsOf, new(matchWeight: NoThresholds));
        Assert.Equal((decision, row, hard, first), (r.Decision, r.Stage3Row, r.HardConflict, r.ReasonCodes[0]));
        Assert.All(r.ReasonCodes, c => Assert.Equal(CodeCatalog.Key(c), c)); // every reason code is bare
        if (decision != IdentityDecision.Match) Assert.DoesNotContain(DirectNameBirthMatch.Reason, r.ReasonCodes);
        if (decision == IdentityDecision.Match) Assert.Equal([DirectNameBirthMatch.Reason], r.ReasonCodes);
        Assert.Equal(note is not null && decision != IdentityDecision.Match, r.ReasonCodes.Contains(DirectNameBirthMatch.CommonName));
        Assert.Equal(note, r.Evidence.GetValueOrDefault(EvidenceGroup.Name)?.Note);
    }

    [Fact]
    public void The_configured_limit_decides_whether_the_name_is_common()
    {
        var stricter = NameFrequencyPolicy.Default.With("TW", new NameFrequencySettings(5, 40));
        var r = IdentityDecisionPolicy.Decide(Customer(), Profile(), [], rules: new(stricter, NoThresholds));
        Assert.Equal((IdentityDecision.ProbableMatch, (int?)Stage3Rows.ConsistentAtPrecision), (r.Decision, r.Stage3Row));
        Assert.Contains(DirectNameBirthMatch.CommonName, r.ReasonCodes);
        Assert.Equal("依 TW 姓名統計，讀法 阮＋彥澄：姓氏 49,289 人，名字在前 100 名外（以 4,094 人計），估計同名同姓 43.2 人，上限 40", r.Evidence[EvidenceGroup.Name].Note);
    }

    /// <summary>
    /// An invented, test-only country on AQ (no real statistics): Latin names, given names first and surname last, one
    /// given-name table, a tiny invented table and population 10,000, factor 1 and limit 10. Its readings take the surname
    /// with all given names, and with the first given name alone when there are more; a full name joins given name first,
    /// as its full-name table lists it. Adding it is one profile and its rows; the rule and the arithmetic are the ones TW
    /// runs through.
    /// </summary>
    private static readonly NameFrequencyCountry Invented = new(
        new NameFrequencyProfile("AQ",
            Qualifies: n => n.Contains(' ', StringComparison.Ordinal) && n.All(c => char.IsAsciiLetter(c) || c == ' '),
            Agree: (a, b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase),
            Readings: n => n.Split(' ') is { Length: >= 2 } t
                ? [(t[^1], string.Join(' ', t[..^1])), .. t.Length > 2 ? new[] { (t[^1], t[0]) } : []] : [],
            Join: (surname, given) => $"{given} {surname}",
            Source: "test-only",
            Lines: () => ["SURNAME\t\tTane\t500", "SURNAME\t\tKereama\t20", "GIVEN\tM\tAroha\t300", "GIVEN\tM\tNiko\t10", "FULL\tM\tWiremu Tane\t50"],
            Population: 10_000,
            GivenTable: _ => "GIVEN"),
        new NameFrequencySettings(1, 10));

    [Theory]
    [InlineData("Niko Kereama", true, "依 AQ 姓名統計，讀法 Kereama＋Niko：姓氏 20 人，名字 10 人，估計同名同姓 0.0 人，上限 10")]
    // Outside its two-row given-name table: the words name that table's size.
    [InlineData("Rawiri Kereama", true, "依 AQ 姓名統計，讀法 Kereama＋Rawiri：姓氏 20 人，名字在前 2 名外（以 10 人計），估計同名同姓 0.0 人，上限 10")]
    [InlineData("Aroha Tane", false, "依 AQ 姓名統計，讀法 Tane＋Aroha：姓氏 500 人，名字 300 人，估計同名同姓 15.0 人，上限 10")]
    [InlineData("Wiremu Tane", false, "依 AQ 姓名統計，全名「WIREMUTANE」在同性別常見姓名表內")]
    // Found only by a reading joined in the country's own order (given name first): Wiremu + Tane.
    [InlineData("Wiremu Hemi Tane", false, "依 AQ 姓名統計，全名「WIREMUTANE」在同性別常見姓名表內")]
    public void A_new_country_is_one_profile_and_its_tables(string name, bool match, string note)
    {
        var s = Customer() with { Names = [name], Nationalities = ["AQ"] };
        var p = Profile() with { Names = [name], Citizenship = ["AQ"] };
        var r = IdentityDecisionPolicy.Decide(s, p, [], rules: new(NameFrequencyPolicy.Default.With(Invented)));
        Assert.Equal(match ? IdentityDecision.Match : IdentityDecision.ProbableMatch, r.Decision);
        Assert.Contains(match ? DirectNameBirthMatch.Reason : DirectNameBirthMatch.CommonName, r.ReasonCodes);
        Assert.Equal(note, r.Evidence[EvidenceGroup.Name].Note);

        // Without its profile the country is outside the rule, as every country but TW is by default.
        var without = IdentityDecisionPolicy.Decide(s, p, []);
        Assert.DoesNotContain(without.ReasonCodes, c => c is DirectNameBirthMatch.Reason or DirectNameBirthMatch.CommonName);
    }

    [Theory]
    [InlineData("no Profile birth date", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("no customer birth date", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("customer birth year only", IdentityDecision.ProbableMatch, Stage3Rows.ConsistentAtPrecision)]
    [InlineData("no birth date on either side", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("the birth year only on both sides", IdentityDecision.ProbableMatch, Stage3Rows.ConsistentAtPrecision)]
    [InlineData("two full birth dates a day apart", IdentityDecision.ProbableMatch, Stage3Rows.ConsistentAtPrecision)]
    public void The_contrast_says_an_agreeing_full_birth_date_would_complete_the_rule_as_decide_does(string cell, IdentityDecision decision, int row)
    {
        var (s, p) = cell switch
        {
            "two full birth dates a day apart" => (Customer(), Profile() with { DatesOfBirth = [new PartialDate(1980, 5, 21)] }),
            "no Profile birth date" => (Customer(), Profile() with { DatesOfBirth = [] }),
            "no customer birth date" => (Customer() with { DateOfBirth = null }, Profile()),
            "customer birth year only" => (Customer() with { DateOfBirth = new PartialDate(1980) }, Profile()),
            "the birth year only on both sides" => BothBorn(Customer(), Profile(), new(1980)),
            "no birth date on either side" => (Customer() with { DateOfBirth = null }, Profile() with { DatesOfBirth = [] }),
            _ => throw new ArgumentOutOfRangeException(nameof(cell), cell, null),
        };
        var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf);
        Assert.Equal((decision, (int?)row), (r.Decision, r.Stage3Row));
        var agree = Assert.Single(DecisionContrast.Of(r, s, p, [], AsOf), c => c is { Field: EvidenceGroup.DateOfBirth, Assumption: Assumption.Agree });
        Assert.Equal((IdentityDecision.Match, (int?)null, DirectNameBirthMatch.Reason, "若完整出生日期相符：身分判斷為姓名與出生日期直接相符 DIRECT_NAME_BIRTH_MATCH（MATCH）"),
            (agree.Decision, agree.Stage3Row, agree.ReasonCode, agree.Text));
        // What Decide gives once both sides supply that date.
        Assert.Equal(IdentityDecision.Match, IdentityDecisionPolicy.Decide(s with { DateOfBirth = Born }, p with { DatesOfBirth = [Born] }, [], AsOf).Decision);
    }

    /// <summary>
    /// Where supplying the customer's birth date would not conclude this rule, the contrast says so too: it is the whole
    /// decision re-run on the pair with that date, stage 1 checks included, reported only when it differs from the decision without it.
    /// </summary>
    [Theory]
    [InlineData("a Profile with a birth year beside its full date", 1980)]
    [InlineData("a Profile role taken at fifteen", 1995)]
    [InlineData("news stating another age", 1980)]
    public void The_contrast_reports_no_match_where_decide_with_the_date_would_not(string cell, int year)
    {
        var born = new PartialDate(year, 5, 20);
        var s = Customer() with { DateOfBirth = null };
        var p = cell switch
        {
            "a Profile with a birth year beside its full date" => Profile() with { DatesOfBirth = [new PartialDate(1980), born] },
            "a Profile role taken at fifteen" => Profile() with { DatesOfBirth = [born], Roles = [new ProfileRole("Director", "Acme Corp", new PartialDate(2010, 5, 1))] },
            "news stating another age" => Profile(),
            _ => throw new ArgumentOutOfRangeException(nameof(cell), cell, null),
        };
        IReadOnlyList<NewsItem> news = cell == "news stating another age" ? [News($"{Han}（30歲）涉嫌詐欺。")] : [];
        var r = IdentityDecisionPolicy.Decide(s, p, news, AsOf, new(matchWeight: NoThresholds));
        var supplied = IdentityDecisionPolicy.Decide(s with { DateOfBirth = born }, p, news, AsOf, new(matchWeight: NoThresholds));
        Assert.NotEqual(IdentityDecision.Match, supplied.Decision);

        var agree = DecisionContrast.Of(r, s, p, news, AsOf, new(matchWeight: NoThresholds)).Where(c => c is { Field: EvidenceGroup.DateOfBirth, Assumption: Assumption.Agree }).ToList();
        Assert.All(agree, c => Assert.Equal((supplied.Decision, supplied.Stage3Row, supplied.ReasonCodes[0]), (c.Decision, c.Stage3Row, c.ReasonCode)));
        Assert.Equal((supplied.Decision, supplied.Stage3Row) != (r.Decision, r.Stage3Row), agree.Count == 1);
    }

    [Fact]
    public void The_contrast_asks_the_rule_under_the_numbers_in_force()
    {
        var p = Profile() with { DatesOfBirth = [] };
        var stricter = NameFrequencyPolicy.Default.With("TW", new NameFrequencySettings(5, 40)); // 阮彥澄 is 43.2
        var r = IdentityDecisionPolicy.Decide(Customer(), p, [], AsOf, new(stricter, NoThresholds));
        Assert.DoesNotContain(DecisionContrast.Of(r, Customer(), p, [], AsOf, new(stricter, NoThresholds)), c => c.ReasonCode == DirectNameBirthMatch.Reason);
        Assert.Equal(IdentityDecision.ProbableMatch, IdentityDecisionPolicy.Decide(Customer(), Profile(), [], AsOf, new(stricter, NoThresholds)).Decision);
    }

    /// <summary>
    /// Under the default set (MATCH at 23.61 or above) the weight does not conclude MATCH on a pair this rule applied to and
    /// refused (identity-adjudication.md#calibration-weight): the row decides as without thresholds, with the rule's own
    /// code for a common name and DIRECT_NAME_BIRTH_NOT_MET for any other refusal. The weights reach the threshold: NAME:EXACT
    /// log2(m / share of the population) with m 0.7840165721761884 over 23,373,283 people, GENDER:EXACT
    /// log2(0.9954460774166839 / 0.8634208030350933) = 0.205, DATE_OF_BIRTH:DAY log2(0.3263290607270435 / 0.003619331488183947) = 6.494.
    /// The share uses the estimated namesakes as the note states them: 阮彥澄 43.2 (25.39), 阮歐陽淑芬 104.5 (24.12); 張文華 1,141.8
    /// (20.67) stays below, so its weight closes nothing.
    /// </summary>
    [Theory]
    [InlineData("the configured limit 40", 43.2, true, DirectNameBirthMatch.CommonName)]
    [InlineData("an unparseable customer birth date finding", 43.2, true, DirectNameBirthMatch.NotMet)]
    [InlineData("a Profile birth date after the analysis date beside the agreeing one", 43.2, true, DirectNameBirthMatch.NotMet)]
    [InlineData("a Profile with a birth year beside its full date", 43.2, true, DirectNameBirthMatch.NotMet)]
    [InlineData("born on 1 January on both sides", 43.2, true, DirectNameBirthMatch.NotMet)]
    [InlineData("no Profile gender", 43.2, false, DirectNameBirthMatch.NotMet)]
    [InlineData("five characters, a married surname before a compound surname", 104.5, true, DirectNameBirthMatch.CommonName)]
    [InlineData("common name", 1_141.8, true, DirectNameBirthMatch.CommonName)]
    public void The_default_weight_does_not_conclude_where_the_rule_refused(string cell, double namesakes, bool gender, string code)
    {
        var (s, p, frequency) = cell switch
        {
            "the configured limit 40" => (Customer(), Profile(), NameFrequencyPolicy.Default.With("TW", new NameFrequencySettings(5, 40))),
            "an unparseable customer birth date finding" => (Customer() with { Findings = ["UNPARSEABLE:出生日期"] }, Profile(), null),
            "a Profile birth date after the analysis date beside the agreeing one" => (Customer(), Profile() with { DatesOfBirth = [Born, new PartialDate(2030, 5, 20)] }, null),
            "a Profile with a birth year beside its full date" => (Customer(), Profile() with { DatesOfBirth = [new PartialDate(1980), Born] }, null),
            "born on 1 January on both sides" => (Customer() with { DateOfBirth = new(1980, 1, 1) }, Profile() with { DatesOfBirth = [new(1980, 1, 1)] }, null),
            "no Profile gender" => (Customer(), Profile() with { Gender = null }, null),
            "five characters, a married surname before a compound surname" =>
                (Customer() with { Names = ["阮歐陽淑芬"], Gender = Gender.Female }, Profile() with { Names = ["阮歐陽淑芬"], Gender = Gender.Female }, (NameFrequencyPolicy?)null),
            "common name" => (Customer() with { Names = ["張文華", "Chang Wen-Hua"] }, Profile() with { Names = ["Chang Wen-Hua", "張文華"] }, null),
            _ => throw new ArgumentOutOfRangeException(nameof(cell), cell, null),
        };
        const double people = 23_373_283;
        var weight = Math.Log2(0.7840165721761884 / (namesakes / people))
            + (gender ? Math.Log2(0.9954460774166839 / 0.8634208030350933) : 0)
            + Math.Log2(0.3263290607270435 / 0.003619331488183947);
        var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf, new(frequency));
        var without = IdentityDecisionPolicy.Decide(s, p, [], AsOf, new(frequency, NoThresholds));
        Assert.Equal(weight, r.MatchWeight!.Total, 9);
        Assert.Equal(cell == "common name", weight < 23.61);
        // The row decides as without thresholds; NOT_MET is added only where it closed the weight's MATCH.
        Assert.NotEqual(IdentityDecision.Match, r.Decision);
        Assert.Equal((without.Decision, without.Stage3Row), (r.Decision, r.Stage3Row));
        Assert.Equal(code == DirectNameBirthMatch.NotMet ? [.. without.ReasonCodes, code] : without.ReasonCodes, r.ReasonCodes);
        Assert.Contains(code, r.ReasonCodes);
    }

    // Where this rule does not apply (the Han names one character apart: no name agrees as written), the weight may still
    // conclude under its own guards: a set with the default thresholds that weighs only the birth date to the day, at 24
    // bits (m 0.5, u 0.5 / 2^24), and the gender (0.205) concludes at 24.205. Never on a 1 January: the likely placeholder of a
    // year closes the weight's MATCH here too, in the decision and in what an agreeing document would change.
    [Theory]
    [InlineData(5, 20, IdentityDecision.Match, ReasonCodes.FsWeightMatch, false)]
    [InlineData(1, 2, IdentityDecision.Match, ReasonCodes.FsWeightMatch, false)]
    [InlineData(1, 1, IdentityDecision.Review, ReasonCodes.PartialSupportOnly, true)]
    public void Where_the_rule_does_not_apply_the_default_thresholds_conclude(int month, int day, IdentityDecision decision, string first, bool notMet)
    {
        var set = FellegiSunterParameters.Default with
        {
            Version = "fs-default-thresholds",
            Levels = new Dictionary<string, FellegiSunterLevel>
            {
                ["DATE_OF_BIRTH:DAY"] = new(0.5, 0.5 / Math.Pow(2, 24)),
                ["GENDER:EXACT"] = new(0.9954460774166839, 0.8634208030350933),
            },
        };
        var (s, p) = BothBorn(Customer() with { Names = [Han] }, Profile() with { Names = ["阮彥誠"] }, new(1980, month, day));
        var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf, new(matchWeight: set));
        Assert.Equal(24 + Math.Log2(0.9954460774166839 / 0.8634208030350933), r.MatchWeight!.Total, 9);
        Assert.Equal((decision, first), (r.Decision, r.ReasonCodes[0]));
        Assert.Equal(notMet, r.ReasonCodes.Contains(DirectNameBirthMatch.NotMet));
        Assert.DoesNotContain(DecisionContrast.Of(r, s, p, [], AsOf, new(matchWeight: set)), c => c.Decision == IdentityDecision.Match);
    }

    [Fact]
    public void An_agreeing_document_reports_the_document_match()
    {
        var r = IdentityDecisionPolicy.Decide(Customer() with { Document = Passport }, Profile() with { Documents = [Passport] }, []);
        Assert.Equal(IdentityDecision.Match, r.Decision);
        Assert.Equal([DirectDocumentMatch.Reason, ReasonCodes.UniqueIdentifierAgreement], r.ReasonCodes);
    }
}
