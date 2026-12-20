using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>
/// Guards of the identity decision, each pinned on its own (identity-adjudication.md): stated-age bounds, the birth-date
/// tolerance's accepted cost, the match weight's guards one at a time, independence of input order, name relaxations in the
/// direct document match and row 4, the resident certificate, gender spellings and record types. Invented person 張文華 /
/// Chang Wen-hua, male, born 1980-05-20, TW.
/// </summary>
[Unit(typeof(IdentityDecisionPolicy))]
public class IdentityGuardTests
{
    private static readonly DateOnly AsOf = new(2026, 12, 3);
    private static readonly PartialDate Born = new(1980, 5, 20);
    private static readonly Document Passport = new("PASSPORT", "P00123456", "TW");
    private const string Org = "宏遠投資股份有限公司";

    private static ScreenedSubject Customer(params string[] names) =>
        new(SubjectRole.Customer, null, names.Length == 0 ? ["張文華"] : names, Gender.Male, Born, ["TW"], null, null, null, null, [], []);

    private static SourceProfile Profile(params string[] names) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, names.Length == 0 ? ["張文華"] : names, [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], [], null, [], []);

    private static NewsItem News(string id, string text, PartialDate on) => new(new("1"), id, "標題", "某報", on, text);

    // Stated-age bounds. An age lies from 1 to 120 (identity-adjudication.md#age-stated-in-a-source): both ends reach the decision as stated-age
    // evidence. Above 120 is no age (ExtractionRuleTests), missing with UNPARSEABLE:statedAge (NewsStatedCheckTests).
    [Theory]
    [InlineData("張文華（1歲）涉嫌詐欺。")]
    [InlineData("張文華（120歲）涉嫌詐欺。")]
    public void A_stated_age_is_read_from_1_to_120(string text)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Profile() with { DatesOfBirth = [Born] }, [News("DOC1", text, new PartialDate(2026, 3, 1))], AsOf);
        Assert.Equal(ReasonCodes.AgeDifferenceAtReport, r.Evidence[EvidenceGroup.StatedAge].Detail);
        Assert.Null(r.Findings);
    }

    // The birth-date tolerance's accepted cost (identity-adjudication.md#birth-date-tolerance): 1 January on the list is compared as a full date,
    // so 1975-01-01 is more than two years before 1977-12-31 and concludes FULL_DOB_CONFLICT, NO_MATCH, though a year 1975
    // would be within two years.
    [Theory]
    [InlineData(1, IdentityDecision.NoMatch, ReasonCodes.FullDobConflict)]
    [InlineData(null, IdentityDecision.ProbableMatch, null)]
    public void A_first_of_january_on_the_list_is_a_full_date(int? day, IdentityDecision decision, string? hard)
    {
        var r = IdentityDecisionPolicy.Decide(Customer() with { DateOfBirth = new PartialDate(1977, 12, 31) },
            Profile() with { DatesOfBirth = [new PartialDate(1975, day, day)] }, [], AsOf);
        Assert.Equal((decision, hard), (r.Decision, r.HardConflict));
    }

    // The match weight's guards, one at a time. MATCH side: a name one letter off (NAME:PARTIAL_NEAR −1, not informative
    // at −2), NATIONALITY:EXACT 2 and DATE_OF_BIRTH:DAY 6 make 7 against a threshold of 5. NO_MATCH side: a far name −3 and a
    // nationality −6 make −9 against −6. Each cell adds one guard and nothing else.
    private static readonly FellegiSunterParameters Set = new FellegiSunterParameters
    {
        Version = "fs-guard-1",
        NoMatchAtOrBelow = -6,
        MatchAtOrAbove = 5,
        InformativeNegativeWeight = -2,
        Levels = new Dictionary<string, FellegiSunterLevel>
        {
            ["NAME:PARTIAL_NEAR"] = new(0.2, 0.4),
            ["NAME:PARTIAL_FAR"] = new(0.1, 0.8),
            ["NATIONALITY:EXACT"] = new(0.8, 0.2),
            ["NATIONALITY:DIFFERENT"] = new(0.0125, 0.8),
            ["DATE_OF_BIRTH:DAY"] = new(0.8, 0.0125),
        },
    }.Validated();

    [Theory]
    [InlineData("MATCH", IdentityDecision.Match, null, ReasonCodes.FsWeightMatch)]
    [InlineData("MATCH, a suspect source record", IdentityDecision.Review, Stage3Rows.PartialSupport, ReasonCodes.PartialSupportOnly)]
    [InlineData("MATCH, an unsettled document", IdentityDecision.Review, Stage3Rows.PartialSupport, ReasonCodes.PartialSupportOnly)]
    [InlineData("NO_MATCH", IdentityDecision.NoMatch, Stage3Rows.NoSupport, ReasonCodes.FsWeightNoMatch)]
    [InlineData("NO_MATCH, a suspect source record", IdentityDecision.Review, Stage3Rows.NoSupport, ReasonCodes.NoNonPrerequisiteSupport)]
    [InlineData("NO_MATCH, suspect national IDs", IdentityDecision.Review, Stage3Rows.Conflict, ReasonCodes.DocumentIdentityConflict)]
    public void Each_guard_of_the_weight_alone_keeps_the_row(string cell, IdentityDecision decision, int? row, string first)
    {
        var matchSide = cell.StartsWith("MATCH", StringComparison.Ordinal);
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["Chang Wen-hua"], null, Born, ["TW"], null, null, null, null, [], []);
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), null, [matchSide ? "Chang Wen-huai" : "Chang Wen-ming"], matchSide ? [Born] : [], [matchSide ? "TW" : "JP"], [],
            [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);
        var id = new Document("TW_NATIONAL_ID", "A123456789");
        (s, p) = cell switch
        {
            "MATCH, a suspect source record" or "NO_MATCH, a suspect source record" => (s, p with { Findings = ["UNPARSEABLE:Address"] }),
            // The Profile's national ID differs, but the customer's number stands elsewhere on it: the document is unsettled.
            "MATCH, an unsettled document" => (s with { Document = id }, p with
            {
                Documents = [id with { Number = "A124556788" }],
                OtherIdentifiers = [new OtherIdentifier("Reference", "A123456789")],
            }),
            // Two valid national IDs on the Profile, one two positions from the customer's: a document conflict, no NATIONAL_ID_CONFLICT.
            "NO_MATCH, suspect national IDs" => (s with { Document = id }, p with { Documents = [id with { Number = "A123456798" }, id with { Number = "A124556788" }] }),
            _ => (s, p),
        };
        var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf, new(matchWeight: Set));
        Assert.Equal((decision, row, first), (r.Decision, r.Stage3Row, r.ReasonCodes[0]));
    }

    // Input order: the decision and its reason codes do not depend on the order of the Profile's documents, birth dates, names and
    // roles, nor of the attached news: reversed and rotated, one list at a time and all together.
    public static TheoryData<string> Pairs => ["MATCH", "NO_MATCH", "REVIEW with a stated age"];

    [Theory]
    [MemberData(nameof(Pairs))]
    public void The_decision_does_not_depend_on_input_order(string pair)
    {
        var (s, p, news) = OrderPair(pair);
        var expected = Outcome(s, p, news);
        Assert.Equal(pair switch
        {
            "MATCH" => "MATCH|||DIRECT_DOCUMENT_MATCH,UNIQUE_IDENTIFIER_AGREEMENT",
            "NO_MATCH" => "NO_MATCH|STATED_DOB_CONFLICT||STATED_DOB_CONFLICT",
            _ => "REVIEW||1|AGE_DIFFERENCE_AT_REPORT,NO_BILATERAL_DIRECT_IDENTIFIER,EVIDENCE_AGAINST_WITHOUT_SUPPORT",
        }, expected);
        foreach (var order in new Func<IReadOnlyList<object>, IReadOnlyList<object>>[] { l => [.. l.Reverse()], l => l.Count == 0 ? l : [.. l.Skip(1), l[0]] })
        {
            List<T> O<T>(IReadOnlyList<T>? list) => [.. order([.. (list ?? []).Cast<object>()]).Cast<T>()];
            Assert.Equal(expected, Outcome(s, p with { Documents = O(p.Documents) }, news));
            Assert.Equal(expected, Outcome(s, p with { DatesOfBirth = O(p.DatesOfBirth) }, news));
            Assert.Equal(expected, Outcome(s, p with { Names = O(p.Names) }, news));
            Assert.Equal(expected, Outcome(s, p with { Roles = O(p.Roles) }, news));
            Assert.Equal(expected, Outcome(s, p, O(news)));
            Assert.Equal(expected, Outcome(s, p with { Documents = O(p.Documents), DatesOfBirth = O(p.DatesOfBirth), Names = O(p.Names), Roles = O(p.Roles) }, O(news)));
        }
    }

    private static string Outcome(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news)
    {
        var r = IdentityDecisionPolicy.Decide(s, p, news, AsOf);
        return $"{CodeOf(r.Decision)}|{r.HardConflict}|{r.Stage3Row}|{string.Join(",", r.ReasonCodes)}";
    }

    private static string CodeOf(IdentityDecision d) => d switch
    {
        IdentityDecision.Match => "MATCH",
        IdentityDecision.NoMatch => "NO_MATCH",
        IdentityDecision.ProbableMatch => "PROBABLE_MATCH",
        _ => "REVIEW",
    };

    private static (ScreenedSubject, SourceProfile, IReadOnlyList<NewsItem>) OrderPair(string pair)
    {
        var s = Customer("張文華", "Chang Wen-hua");
        var p = Profile("張文華", "Chang Wen-hua", "張文樺") with
        {
            Documents = [new Document("PASSPORT", "X9876543", "JP"), new Document("TW_RESIDENT_CERTIFICATE", "A800000001"), new Document("PASSPORT", "P00654321", "US")],
            Roles = [new ProfileRole("經理", Org, new PartialDate(2010, 1, 1)), new ProfileRole("顧問", "某某股份有限公司", new PartialDate(2015, 3, 1))],
        };
        return pair switch
        {
            // An agreeing passport among other documents, an agreeing full date beside a year it covers, a compatible stated age.
            "MATCH" => (s with { Document = Passport }, p with { Documents = [.. p.Documents!, Passport], DatesOfBirth = [new PartialDate(1980), Born] },
                [News("DOC1", "張文華涉嫌詐欺。", new PartialDate(2026, 3, 1)), News("DOC2", "張文華（45歲）遭起訴。", new PartialDate(2026, 3, 1))]),
            // Every stated age far, the Profile without a DOB: STATED_DOB_CONFLICT.
            "NO_MATCH" => (s, p, [News("DOC1", "張文華（70歲）涉嫌詐欺。", new PartialDate(2026, 3, 1)), News("DOC2", "被告張文華（69歲）遭起訴。", new PartialDate(2025, 3, 1))]),
            // A far age in one item and a compatible one in another: REVIEW, row 1.
            _ => (s, p, [News("DOC1", "張文華（70歲）涉嫌詐欺。", new PartialDate(2026, 3, 1)), News("DOC2", "張文華（44歲）遭起訴。", new PartialDate(2025, 3, 1))]),
        };
    }

    // Name relaxations (identity-adjudication.md#name-comparison, #direct-document-match, #stage-3-table): a surname moved
    // and folded diacritics are EXACT (NameComparisonTests), so they meet the direct document match and row 4; a romanisation
    // variant is PARTIAL: it meets the direct document match, which names it, but not row 4 (every prerequisite EXACT), so it is row 5.
    [Theory]
    [InlineData("Chang Wen-hua", "Wen-hua Chang", "TW", IdentityDecision.ProbableMatch, Stage3Rows.ConsistentAtPrecision)]
    [InlineData("Nguyễn Văn An", "Nguyen Van An", "VN", IdentityDecision.ProbableMatch, Stage3Rows.ConsistentAtPrecision)]
    [InlineData("Chang Wen-hua", "Zhang Wenhua", "TW", IdentityDecision.Review, Stage3Rows.PartialSupport)]
    public void Disclosed_name_relaxations_in_the_direct_document_match_and_row_four(string subject, string profile, string country,
        IdentityDecision withoutDocument, int row)
    {
        var s = Customer(subject) with { Nationalities = [country] };
        var p = Profile(profile) with { Citizenship = [country], DatesOfBirth = [new PartialDate(1980)] };

        var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf);
        Assert.Equal((withoutDocument, (int?)row), (r.Decision, r.Stage3Row));
        var withDocument = IdentityDecisionPolicy.Decide(s with { Document = Passport }, p with { Documents = [Passport] }, [], AsOf);
        Assert.Equal((IdentityDecision.Match, DirectDocumentMatch.Reason), (withDocument.Decision, withDocument.ReasonCodes[0]));
    }

    // A resident certificate is a document issued to one natural person (extraction-and-normalization.md#documents): the
    // same number and country is UNIQUE support, the direct document match. Its new form, second character 8 or 9, passes
    // no national-ID check digit, which applies to TW_NATIONAL_ID only.
    [Theory]
    [InlineData("A800000001")]
    [InlineData("A900000001")]
    public void A_resident_certificate_with_8_or_9_identifies_its_holder(string number)
    {
        Assert.False(TaiwanIds.IsNationalId(number));
        var certificate = new Document("TW_RESIDENT_CERTIFICATE", number);
        var r = IdentityDecisionPolicy.Decide(Customer() with { Document = certificate }, Profile() with { Documents = [certificate with { IssuingCountry = "TW" }] }, [], AsOf);
        Assert.Equal(Strength.Unique, r.Evidence[EvidenceGroup.Document].Strength);
        Assert.Equal((IdentityDecision.Match, DirectDocumentMatch.Reason), (r.Decision, r.ReasonCodes[0]));
    }

    // Gender spellings (extraction-and-normalization.md: 男, 男性, M, Male, 女, 女性, F, Female in any case and width; any
    // other is missing): an unread spelling is no value and no conflict. The other spellings: RealShapeReaderTests.
    [Theory]
    [InlineData("ｍａｌｅ", Gender.Male)]
    [InlineData("man", null)]
    [InlineData("男生", null)]
    [InlineData("小姐", null)]
    public void Only_the_listed_gender_spellings_are_read(string raw, Gender? read)
    {
        Assert.Equal(read, SourceValues.Gender(raw));
        var r = IdentityDecisionPolicy.Decide(Customer() with { Gender = Gender.Female }, Profile() with { Gender = SourceValues.Gender(raw) }, [], AsOf);
        Assert.Equal(read == Gender.Male ? ReasonCodes.GenderConflict : null, r.HardConflict);
    }

    // The record is a person when its type is read as a natural person by the party type's vocabulary (Person, Individual,
    // Natural Person, 自然人, in any case and spacing; identity-adjudication.md#evidence-groups); any other type is not, and a
    // natural-person subject against it is NON_PERSON_SUBJECT_REVIEW. "Person" is every fixture's default.
    [Theory]
    [InlineData("PERSON", IdentityDecision.Match, DirectDocumentMatch.Reason)]
    [InlineData("Individual", IdentityDecision.Match, DirectDocumentMatch.Reason)]
    [InlineData("Entity", IdentityDecision.Review, ReasonCodes.NonPersonSubjectReview)]
    public void A_record_type_is_a_person_only_when_read_as_a_natural_person(string type, IdentityDecision decision, string first)
    {
        var r = IdentityDecisionPolicy.Decide(Customer() with { Document = Passport }, Profile() with { Documents = [Passport], RecordType = type }, [], AsOf);
        Assert.Equal((decision, first), (r.Decision, r.ReasonCodes[0]));
    }
}
