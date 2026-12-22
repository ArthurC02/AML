using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// docs/domain/screening-and-sources.md#leaning-of-a-review, a row per cell of its table and the list types beside it: the
/// leaning is a fact of the pair's assessment, its code among the reasons, and changes neither the result nor the priority.
/// </summary>
[Unit(typeof(AssessmentPolicy))]
public class ReviewLeaningTests
{
    public enum Note { None, AgainstWithoutSupport }

    // A PROBABLE_MATCH here is strong without a concluding rule, as the identity decision establishes it; the pairs below build it.
    private static IdentityResult Identity(IdentityDecision decision, Note note) =>
        new(new Dictionary<EvidenceGroup, Evidence>(), null, decision == IdentityDecision.ProbableMatch ? 2 : 6, decision, note == Note.AgainstWithoutSupport
            ? [ReasonCodes.NoNonPrerequisiteSupport, ReasonCodes.EvidenceAgainstWithoutSupport]
            : [ReasonCodes.NoNonPrerequisiteSupport])
        { StrongWithoutConcludingRule = decision == IdentityDecision.ProbableMatch };

    private static SourceCondition Condition(ListType type, ConditionStatus status) =>
        new(type, status, ConditionBasis.CategoryMapping, [], LegalStage.Unknown, null, SourceConditions.PolicyVersion, []);

    private const string FirmName = "鼎盛資產管理股份有限公司";
    private static readonly PartialDate Opened = new(2020, 1, 1);
    private static readonly PartialDate Died = new(2015, 1, 1);
    private static readonly Document Passport = new("PASSPORT", "P12345678", "TW");
    private static readonly SourceCategory Fraud = new("Special Interest Person (SIP)", "Fraud");

    private static ScreenedSubject Person(string name, PartialDate? dob = null) =>
        new(SubjectRole.Customer, null, [name], Gender.Male, dob, ["TW"], null, null, null, null, [], []);

    private static SourceProfile Listed(string name, params PartialDate[] dobs) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, [name], dobs, ["TW"], [], [Fraud], [], [], [], null, [], []);

    private static ScreenedSubject Firm(string tax, params string[] nationalities) =>
        new(SubjectRole.Customer, null, [FirmName], null, null, nationalities, null, null, new FieldValue(tax, ValueState.Present), null, [], [], PartyType: "法人");

    private static SourceProfile Organisation(params Document[] documents) =>
        new(ProfileKey.Of("DJ:9"), null, [FirmName], [], ["TW"], [], [Fraud], [], [], [], null, [], [], documents, RecordType: "Entity");

    private static Document Registration(string number, string country = "TW", string label = "統一編號") =>
        new("REGISTRATION_NUMBER", number, country) { TypeAsWritten = label };

    private static Document Imo(string number) => new("IMO_NUMBER", "IMO" + number, "PA");

    private static ProfileNotes Notes(string text) => new($"Profile: {text}", "名單資料_1.txt:1", [new ProfileNotePart("Profile", text)]);

    private static NewsItem News(string text) => new(new("1"), "DOC1", "標題", "某報", new PartialDate(2026, 3, 1), text);

    private static IReadOnlyList<NewsItem> NewsOf(string input) => input switch
    {
        "row 2, news states another birth date" => [News("張文華（1950年3月12日生）")],
        "row 2, news states another gender" => [News("張文華（女）")],
        "row 2, news states another age" => [News("張文華（70歲）")],
        _ => [],
    };

    private static (ScreenedSubject Subject, SourceProfile Profile) Pair(string input)
    {
        var born = new PartialDate(1980, 5, 20);
        var named = Person("張文華", born) with { Names = ["張文華", "Chang Wen-Hua"], Document = Passport };
        var namedRecord = Listed("張文華") with { Names = ["張文華", "Chang Wen-Hua"], Documents = [Passport] };
        var ownId = new Document("TW_NATIONAL_ID", "A123456789");
        var elsewhere = (Person("Chang Wen-hua", born) with { Document = ownId, ReferenceNumber = "R39284" },
            Listed("Chang Wen-hua", born) with
            {
                Documents = [new Document("TW_NATIONAL_ID", "A124556788")],
                OtherIdentifiers = [new OtherIdentifier("Reference", "R39284"), new OtherIdentifier("Reference", ownId.Number)],
            });
        var row3Subject = Person("張文華", new PartialDate(1970, 5, 20)) with { Employments = [new Employment("福爾摩沙貿易股份有限公司", null, new PartialDate(2005, 1, 1), new PartialDate(2010, 12, 31))] };
        var row3Profile = Listed("Chang Wen-hua", new PartialDate(1970, 5, 20)) with { Roles = [new ProfileRole("經理", "福爾摩沙貿易股份有限公司", new PartialDate(2005, 1, 1), new PartialDate(2010, 12, 31))] };
        var proprietor = Person("John Smith", new PartialDate(1980, 5, 20)) with { Document = Passport, PartyType = "Natural Person (sole proprietor)" };
        var proprietorRecord = Listed("John Smith") with { Documents = [Passport], Notes = Notes("John Smith was charged in 2005.") };
        var hongKong = Organisation(Registration("53917462", "HK", "Registration Number")) with { Citizenship = ["HK"] };
        return input switch
        {
            "row 2" => (Person("張文華") with { Document = Passport }, Listed("張文") with { Documents = [Passport] }),
            "row 2, dead before the opening" => (Person("張文華") with { Document = Passport, AccountOpenedOn = Opened }, Listed("張文") with { Documents = [Passport], DateOfDeath = Died }),
            "row 3" => (row3Subject, row3Profile),
            "row 3, dead before the opening" => (row3Subject with { AccountOpenedOn = Opened }, row3Profile with { DateOfDeath = Died }),
            "row 3, the customer's ID only among the record's other identifiers" => elsewhere,
            "row 4" => (Person("張文華", new PartialDate(1980)), Listed("張文華", new PartialDate(1980))),
            "row 2, calendar-pattern birth date" => (named, namedRecord with { DatesOfBirth = [new PartialDate(1969, 5, 20)] }),
            "row 2, notes state a far birth date" => (named, namedRecord with { Notes = Notes("Chang Wen-Hua was born in 1950.") }),
            "row 2, news states another birth date" or "row 2, news states another age" => (named, namedRecord with { DatesOfBirth = [born] }),
            "row 2, news states another gender" => (named, namedRecord),
            "row 2, native name differs" => (named, namedRecord with { Names = ["章文華", "Chang Wen-Hua"] }),
            "row 2, model-read record" => (named, namedRecord with { Findings = [Findings.ModelRead] }),
            "row 2, an unparseable field" => (Person("張文華") with { Document = Passport }, Listed("張文") with { Documents = [Passport], Findings = ["UNPARSEABLE:Place of Birth"] }),
            "row 2, scattered birth dates, one agrees" => (Person("張文華", born) with { Document = Passport }, Listed("張文", born, new PartialDate(1955, 1, 1)) with { Documents = [Passport] }),
            "sole proprietor, death flag contradicts the date" => (proprietor, proprietorRecord with { Deceased = false, DateOfDeath = Died }),
            "sole proprietor" => (proprietor, proprietorRecord),
            "sole proprietor, notes cut" => (proprietor, proprietorRecord with { Findings = [Findings.NotesTruncated] }),
            "sole proprietor, notes unread" => (proprietor, proprietorRecord with { Notes = Notes("John Smith was charged in 2005. ".PadRight(ProfileNotes.MaxCharacters + 1, 'x')) }),
            "entity, generic label" => (Firm("53917462", "TW"), Organisation(Registration("53917462", label: "Registration Number"))),
            "entity, failing check" => (Firm("53917463", "TW"), Organisation(Registration("53917463"))),
            "entity, Hong Kong" => (Firm("53917462", "HK"), hongKong),
            "entity, names differ" => (Firm("53917462", "TW") with { Names = ["宏遠投資股份有限公司"] }, Organisation(Registration("53917462", label: "Registration Number"))),
            "entity, IMO equal, registrations differ" => (Firm("53917462", "TW") with { Document = Imo("9123453"), PartyType = "船舶" },
                Organisation(Imo("9123453"), Registration("24536817")) with { RecordType = "Vessel" }),
            "entity, registration equal, IMOs differ" => (Firm("53917462", "TW") with { Document = Imo("9234563") }, Organisation(Registration("53917462"), Imo("9123453"))),
            "entity, a second registration on the record" => (Firm("53917462", "TW"), Organisation(Registration("53917462"), Registration("24536817"))),
            "entity, a second registration on the subject" => (Firm("24536817", "TW") with { Document = Registration("53917462") }, Organisation(Registration("53917462"))),
            "entity, a country beside an unread value in one cell" => (Firm("53917462", "HK / Atlantis"), hongKong),
            _ => (Firm("53917462", "HK / Atlantis") with { Findings = [$"{Findings.Ambiguous}:國籍 1"] }, hongKong),
        };
    }

    // A PROBABLE_MATCH leans toward MATCH only on a unique identifier or strong support (row 2, the entity identifier's
    // agreement included, or row 3) with nothing beside it that blocks an automatic MATCH (identity-rules.md#strong-counter-evidence;
    // for an organisation record, no other identifier that contradicts the pair, whatever the names): built pairs, decided and
    // assessed as a Case does. Invented values; the label is literal.
    [Theory]
    [InlineData("row 2", IdentityDecision.ProbableMatch, "符合（待審核）")]
    [InlineData("row 2, dead before the opening", IdentityDecision.ProbableMatch, "待審核")]
    [InlineData("row 3", IdentityDecision.ProbableMatch, "符合（待審核）")]
    [InlineData("row 3, dead before the opening", IdentityDecision.ProbableMatch, "待審核")]
    // The Claude session's reading (2026-12-21): an unsettled document, and a sole proprietor's record whose deceased flag
    // contradicts its date, refuse the leaning; what is no counter-evidence for a MATCH refuses none.
    [InlineData("row 3, the customer's ID only among the record's other identifiers", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.StrongSupport)]
    [InlineData("row 4", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.ConsistentAtPrecision)]
    [InlineData("row 2, calendar-pattern birth date", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.UniqueIdentifier)]
    [InlineData("row 2, notes state a far birth date", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.UniqueIdentifier)]
    [InlineData("row 2, news states another birth date", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.UniqueIdentifier)]
    [InlineData("row 2, news states another gender", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.UniqueIdentifier)]
    [InlineData("row 2, news states another age", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.UniqueIdentifier)]
    [InlineData("row 2, native name differs", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.UniqueIdentifier)]
    [InlineData("row 2, model-read record", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.UniqueIdentifier)]
    [InlineData("row 2, an unparseable field", IdentityDecision.ProbableMatch, "符合（待審核）", Stage3Rows.UniqueIdentifier)]
    [InlineData("row 2, scattered birth dates, one agrees", IdentityDecision.ProbableMatch, "符合（待審核）", Stage3Rows.UniqueIdentifier)]
    [InlineData("sole proprietor, death flag contradicts the date", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.UniqueIdentifier)]
    [InlineData("sole proprietor", IdentityDecision.ProbableMatch, "符合（待審核）")]
    [InlineData("sole proprietor, notes cut", IdentityDecision.ProbableMatch, "待審核")]
    [InlineData("sole proprietor, notes unread", IdentityDecision.ProbableMatch, "待審核")]
    [InlineData("entity, generic label", IdentityDecision.ProbableMatch, "符合（待審核）")]
    [InlineData("entity, failing check", IdentityDecision.ProbableMatch, "符合（待審核）")]
    [InlineData("entity, Hong Kong", IdentityDecision.ProbableMatch, "符合（待審核）")]
    [InlineData("entity, names differ", IdentityDecision.ProbableMatch, "符合（待審核）")]
    [InlineData("entity, IMO equal, registrations differ", IdentityDecision.ProbableMatch, "待審核")]
    [InlineData("entity, registration equal, IMOs differ", IdentityDecision.ProbableMatch, "待審核")]
    [InlineData("entity, a second registration on the record", IdentityDecision.ProbableMatch, "待審核")]
    [InlineData("entity, a second registration on the subject", IdentityDecision.ProbableMatch, "待審核")]
    [InlineData("entity, a country beside an unread value in one cell", IdentityDecision.Review, "待審核")]
    [InlineData("entity, the same with the reader's finding", IdentityDecision.Review, "待審核")]
    public void A_PROBABLE_MATCH_leans_toward_MATCH_on_strong_evidence_with_nothing_against(string input, IdentityDecision decision, string label, int? row = null)
    {
        var (s, p) = Pair(input);
        var identity = IdentityDecisionPolicy.Decide(s, p, NewsOf(input));
        Assert.Equal(decision, identity.Decision);
        if (row is not null) Assert.Equal(row, identity.Stage3Row);
        foreach (var status in new[] { ConditionStatus.Hit, ConditionStatus.Unknown })
        {
            var pair = AssessmentPolicy.Assess([Condition(ListType.Pep, status)], identity);
            Assert.Equal(label, ResultLabels.Of(pair.Result, pair.Leaning));
            Assert.Equal(label == "符合（待審核）", pair.ReasonCodes.Contains(AssessmentPolicy.ReviewLeansMatch));
        }
        var notHit = AssessmentPolicy.Assess([Condition(ListType.Pep, ConditionStatus.NotHit)], identity);
        Assert.Equal((ScreeningAssessment.NotApplicable, Leaning.None), (notHit.Result, notHit.Leaning));
    }

    // The conditions as their types and, in the same order, their statuses.
    [Theory]
    [InlineData(IdentityDecision.Review, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.TowardNoMatch)]
    [InlineData(IdentityDecision.Review, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.Unknown }, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.TowardNoMatch)]
    [InlineData(IdentityDecision.Review, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia, ListType.Sanction }, new[] { ConditionStatus.Hit, ConditionStatus.NotHit }, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.TowardNoMatch)]
    [InlineData(IdentityDecision.Review, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia, ListType.Sanction }, new[] { ConditionStatus.Hit, ConditionStatus.Unknown }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.None)]
    [InlineData(IdentityDecision.Review, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia, ListType.Pep }, new[] { ConditionStatus.Hit, ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None)]
    [InlineData(IdentityDecision.Review, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia, ListType.Rca }, new[] { ConditionStatus.Hit, ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None)]
    [InlineData(IdentityDecision.Review, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia, ListType.OtherOfficialList }, new[] { ConditionStatus.Hit, ConditionStatus.Unknown }, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None)]
    [InlineData(IdentityDecision.Review, Note.AgainstWithoutSupport, new[] { ListType.Sanction }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.None)]
    [InlineData(IdentityDecision.Review, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.NotHit }, ScreeningAssessment.NotApplicable, null, Leaning.None)]
    [InlineData(IdentityDecision.Review, Note.None, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None)]
    // Toward MATCH (user, 2026-12-21: 「如果提供的資訊足夠高，但沒有關鍵判定是MATCH，則為REVIEW(MATCH)」): a row-2 PROBABLE_MATCH behind
    // any list type HIT or UNKNOWN, the note of evidence against without support being no counter-evidence; NOT_HIT has none.
    [InlineData(IdentityDecision.ProbableMatch, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.TowardMatch)]
    [InlineData(IdentityDecision.ProbableMatch, Note.None, new[] { ListType.Sanction }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.TowardMatch)]
    [InlineData(IdentityDecision.ProbableMatch, Note.None, new[] { ListType.Sanction }, new[] { ConditionStatus.Unknown }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.TowardMatch)]
    [InlineData(IdentityDecision.ProbableMatch, Note.None, new[] { ListType.Sanction }, new[] { ConditionStatus.NotHit }, ScreeningAssessment.NotApplicable, null, Leaning.None)]
    [InlineData(IdentityDecision.ProbableMatch, Note.None, new[] { ListType.Pep }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.TowardMatch)]
    [InlineData(IdentityDecision.ProbableMatch, Note.None, new[] { ListType.Pep }, new[] { ConditionStatus.Unknown }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.TowardMatch)]
    [InlineData(IdentityDecision.ProbableMatch, Note.None, new[] { ListType.Pep }, new[] { ConditionStatus.NotHit }, ScreeningAssessment.NotApplicable, null, Leaning.None)]
    [InlineData(IdentityDecision.ProbableMatch, Note.None, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.TowardMatch)]
    [InlineData(IdentityDecision.ProbableMatch, Note.None, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.Unknown }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.TowardMatch)]
    [InlineData(IdentityDecision.ProbableMatch, Note.None, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.NotHit }, ScreeningAssessment.NotApplicable, null, Leaning.None)]
    [InlineData(IdentityDecision.ProbableMatch, Note.None, new[] { ListType.AdverseMedia, ListType.Sanction }, new[] { ConditionStatus.Hit, ConditionStatus.Unknown }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.TowardMatch)]
    [InlineData(IdentityDecision.Review, Note.None, new[] { ListType.Sanction }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.None)]
    // A MATCH is REVIEW only through its UNKNOWN condition: the identity is concluded, the condition is what is open, so no leaning.
    [InlineData(IdentityDecision.Match, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.Unknown }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.None)]
    [InlineData(IdentityDecision.Match, Note.None, new[] { ListType.Pep }, new[] { ConditionStatus.Unknown }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.None)]
    [InlineData(IdentityDecision.Match, Note.None, new[] { ListType.Pep }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Hit, null, Leaning.None)]
    [InlineData(IdentityDecision.NoMatch, Note.None, new[] { ListType.Sanction }, new[] { ConditionStatus.Hit }, ScreeningAssessment.NoHit, null, Leaning.None)]
    public void A_REVIEW_leans_only_where_its_rule_holds(IdentityDecision decision, Note note, ListType[] types, ConditionStatus[] statuses,
        ScreeningAssessment result, ReviewPriority? priority, Leaning leaning)
    {
        Assert.Equal(types.Length, statuses.Length);
        var pair = AssessmentPolicy.Assess([.. types.Zip(statuses, Condition)], Identity(decision, note));

        Assert.Equal((result, priority, leaning), (pair.Result, pair.Priority, pair.Leaning));
        Assert.Equal((leaning == Leaning.TowardNoMatch, leaning == Leaning.TowardMatch),
            (pair.ReasonCodes.Contains(AssessmentPolicy.ReviewLeansNoMatch), pair.ReasonCodes.Contains(AssessmentPolicy.ReviewLeansMatch)));
    }
}
