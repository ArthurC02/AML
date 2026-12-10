using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.Identity;

/// <summary>
/// Direct document and birth match (identity-adjudication.md#direct-document-and-birth-match): the same unique document,
/// the same one full birth date, names that relate though not EXACT, and nothing against the pair: MATCH. Each condition
/// failing alone keeps the decision the earlier rules and stage 3 give. Invented person: 阮彥澄, male, born 1980-05-20,
/// passport P00123456 (TW); the Profile writes the name 阮彥誠 (one character off).
/// </summary>
public class DirectDocumentBirthMatchTests
{
    private static readonly PartialDate Born = new(1980, 5, 20);
    private static readonly Document Passport = new("PASSPORT", "P00123456", "TW");
    private static readonly Document NationalId = new("TW_NATIONAL_ID", "A123456789");
    private static readonly DateOnly AsOf = new(2026, 12, 2);

    private static ScreenedSubject Customer() =>
        new(SubjectRole.Customer, null, ["阮彥澄"], Gender.Male, Born, ["TW"], null, null, null, null, [], []) { Document = Passport };

    private static SourceProfile Profile() =>
        new("DJ:1", Gender.Male, ["阮彥誠"], [Born], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []) { Documents = [Passport] };

    private static readonly ProfileNotes CutNotes =
        new("Profile: Juan Yen-Chang was charged in 2005.", "名單資料_1.txt:20", [new ProfileNotePart("Profile", "Juan Yen-Chang was charged in 2005.")]);

    private static NewsItem News(string text) => new("1", "DOC1", "標題", "某報", new PartialDate(2026, 3, 1), text);

    // Without the match weight's thresholds, so that each cell shows what the rules give.
    private static readonly FellegiSunterParameters NoThresholds =
        FellegiSunterParameters.Default with { Version = "fs-no-thresholds", NoMatchAtOrBelow = null, MatchAtOrAbove = null };

    private const string Rule = DirectDocumentBirthMatch.Reason;
    private const string Unique = ReasonCodes.UniqueIdentifierAgreement;

    [Theory]
    // Every condition holds: the name one character off, a married surname in front, a changed given name.
    [InlineData("minimal pair", IdentityDecision.Match, null, null, Rule)]
    [InlineData("married surname in front", IdentityDecision.Match, null, null, Rule)]
    [InlineData("legal name change", IdentityDecision.Match, null, null, Rule)]
    [InlineData("a romanised name one letter off", IdentityDecision.Match, null, null, Rule)]
    // 5: the direct document match comes first and keeps its code.
    [InlineData("names EXACT", IdentityDecision.Match, null, null, DirectDocumentMatch.Reason)]
    [InlineData("romanisation variant", IdentityDecision.Match, null, null, DirectDocumentMatch.Reason)]
    // 1: one agreeing document of unique strength, settled.
    [InlineData("no customer document", IdentityDecision.Review, Stage3Rows.PartialSupport, null, ReasonCodes.PartialSupportOnly)]
    [InlineData("no Profile document", IdentityDecision.Review, Stage3Rows.PartialSupport, null, ReasonCodes.PartialSupportOnly)]
    [InlineData("documents differ", IdentityDecision.Review, Stage3Rows.Conflict, null, ReasonCodes.DocumentIdentityConflict)]
    [InlineData("document types differ", IdentityDecision.Review, Stage3Rows.PartialSupport, null, ReasonCodes.PartialSupportOnly)]
    [InlineData("issuing countries differ", IdentityDecision.Review, Stage3Rows.PartialSupport, null, ReasonCodes.PartialSupportOnly)]
    [InlineData("contradictory Profile national IDs", IdentityDecision.Review, null, null, ReasonCodes.SourceQualityDowngrade)]
    // A type not issued to one natural person agrees as LOW support: with the full birth date (HIGH) that is row 3.
    [InlineData("a household card number", IdentityDecision.ProbableMatch, Stage3Rows.StrongSupport, null, ReasonCodes.StrongSupportCombination)]
    [InlineData("an unknown document type", IdentityDecision.ProbableMatch, Stage3Rows.StrongSupport, null, ReasonCodes.StrongSupportCombination)]
    // A placeholder number is no number: the full birth date alone, row 5.
    [InlineData("passport number P0000000", IdentityDecision.Review, Stage3Rows.PartialSupport, null, ReasonCodes.PartialSupportOnly)]
    [InlineData("passport number 1234567", IdentityDecision.Review, Stage3Rows.PartialSupport, null, ReasonCodes.PartialSupportOnly)]
    [InlineData("passport number 7654321", IdentityDecision.Review, Stage3Rows.PartialSupport, null, ReasonCodes.PartialSupportOnly)]
    // 2: one clean full birth date on both sides.
    [InlineData("Profile birth year only", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("Profile birth month only", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("customer birth year only", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("no Profile birth date", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("birth dates a day apart", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("a second Profile birth date", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("a 1 January placeholder beside the agreeing date", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("an unparseable customer birth date finding", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("Profile birth date 11 years off on the same day", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    // A full date on 1 January, the likely placeholder of a year (the dates must be equal, so it is on both sides).
    [InlineData("1 January on both sides", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    // A Profile date on 1 January the customer's date is not: the dates differ, so BirthAgrees declines.
    [InlineData("1 January on the Profile only", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    // Notes cut at the reader's limit: with a Profile DOB of its own no notes rule reads them, so no gap reaches this rule.
    [InlineData("Profile notes cut at the reader's limit", IdentityDecision.Match, null, null, Rule)]
    // A suspect record: a sentinel date of death (UNPARSEABLE:dateOfDeath). The direct document match does not read it.
    [InlineData("a suspect Profile record", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("a suspect Profile record, names EXACT", IdentityDecision.Match, null, null, DirectDocumentMatch.Reason)]
    // Any UNPARSEABLE Profile finding but an absent value's (a gender or document number identified as a non-value).
    [InlineData("an unparseable Profile value", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    // Marked not deceased beside a date of death: a source-quality concern that holds a person pair at REVIEW.
    [InlineData("not deceased beside a date of death", IdentityDecision.Review, null, null, ReasonCodes.SourceQualityDowngrade)]
    // 3: the names relate.
    [InlineData("names in different scripts", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("no Profile name", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    // 4: nothing against the pair.
    [InlineData("nationalities differ", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("genders differ", IdentityDecision.Review, null, ReasonCodes.GenderConflict, ReasonCodes.GenderConflict)]
    [InlineData("native names differ under agreeing romanised names", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("news birth date differs", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("news gender differs", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("stated age differs", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("death before account opening", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("model-read Profile", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("legal-person customer", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, Unique)]
    [InlineData("entity record", IdentityDecision.Review, null, null, ReasonCodes.NonPersonSubjectReview)]
    public void The_rule_concludes_only_when_every_condition_holds(string cell, IdentityDecision decision, int? row, string? hard, string first)
    {
        var (s, p) = (Customer(), Profile());
        (s, p) = cell switch
        {
            "minimal pair" or "news birth date differs" or "news gender differs" or "stated age differs" => (s, p),
            "married surname in front" => (s with { Names = ["林美玲"], Gender = Gender.Female }, p with { Names = ["陳林美玲"], Gender = Gender.Female }),
            "legal name change" => (s, p with { Names = ["阮志豪"] }),
            "a romanised name one letter off" => (s with { Names = ["Juan Yen-Cheng"] }, p with { Names = ["Juan Yen-Chang"] }),
            "names EXACT" => (s, p with { Names = ["阮彥澄"] }),
            "romanisation variant" => (s with { Names = ["Juan Yen-Cheng"] }, p with { Names = ["Ruan Yancheng"] }),
            "no customer document" => (s with { Document = null }, p),
            "no Profile document" => (s, p with { Documents = [] }),
            "documents differ" => (s, p with { Documents = [Passport with { Number = "P00654321" }] }),
            "document types differ" => (s, p with { Documents = [NationalId with { Number = Passport.Number }] }),
            "issuing countries differ" => (s, p with { Documents = [Passport with { IssuingCountry = "JP" }] }),
            "contradictory Profile national IDs" => (s, p with { Documents = [Passport, NationalId, NationalId with { Number = "A124556788" }] }),
            "Profile birth year only" => (s, p with { DatesOfBirth = [new PartialDate(1980)] }),
            "Profile birth month only" => (s, p with { DatesOfBirth = [new PartialDate(1980, 5)] }),
            "customer birth year only" => (s with { DateOfBirth = new PartialDate(1980) }, p),
            "no Profile birth date" => (s, p with { DatesOfBirth = [] }),
            "birth dates a day apart" => (s, p with { DatesOfBirth = [new PartialDate(1980, 5, 21)] }),
            "a second Profile birth date" => (s, p with { DatesOfBirth = [Born, new PartialDate(1981, 2, 3)] }),
            "a 1 January placeholder beside the agreeing date" => (s, p with { DatesOfBirth = [Born, new PartialDate(1900, 1, 1)] }),
            "an unparseable customer birth date finding" => (s with { Findings = ["UNPARSEABLE:出生日期"] }, p),
            "Profile birth date 11 years off on the same day" => (s, p with { DatesOfBirth = [new PartialDate(1969, 5, 20)] }),
            "1 January on both sides" => (s with { DateOfBirth = new PartialDate(1980, 1, 1) }, p with { DatesOfBirth = [new PartialDate(1980, 1, 1)] }),
            "1 January on the Profile only" => (s, p with { DatesOfBirth = [new PartialDate(1980, 1, 1)] }),
            "Profile notes cut at the reader's limit" => (s, p with { Names = ["阮彥誠", "Juan Yen-Chang"], Findings = [Findings.NotesTruncated], Notes = CutNotes }),
            "a suspect Profile record" => (s, p with { DateOfDeath = new PartialDate(1900, 1, 1) }),
            "an unparseable Profile value" => (s, p with { Findings = ["UNPARSEABLE:Address"] }),
            "not deceased beside a date of death" => (s, p with { DateOfDeath = new PartialDate(2020, 1, 1), Deceased = false }),
            "a suspect Profile record, names EXACT" => (s, p with { Names = ["阮彥澄"], DateOfDeath = new PartialDate(1900, 1, 1) }),
            "a household card number" => (s with { Document = new Document("FAMILY_CARD", "F0938271", "TW") }, p with { Documents = [new Document("FAMILY_CARD", "F0938271", "TW")] }),
            "an unknown document type" => (s with { Document = Passport with { Type = "MEMBERSHIP_CARD" } }, p with { Documents = [Passport with { Type = "MEMBERSHIP_CARD" }] }),
            "passport number P0000000" => (s with { Document = Passport with { Number = "P0000000" } }, p with { Documents = [Passport with { Number = "P0000000" }] }),
            "passport number 1234567" => (s with { Document = Passport with { Number = "1234567" } }, p with { Documents = [Passport with { Number = "1234567" }] }),
            "passport number 7654321" => (s with { Document = Passport with { Number = "7654321" } }, p with { Documents = [Passport with { Number = "7654321" }] }),
            "names in different scripts" => (s, p with { Names = ["Juan Yen-Cheng"] }),
            "no Profile name" => (s, p with { Names = ["N/A"] }),
            "nationalities differ" => (s, p with { Citizenship = ["JP"] }),
            "genders differ" => (s, p with { Gender = Gender.Female }),
            "native names differ under agreeing romanised names" => (s with { Names = ["阮彥澄", "Juan Yen-Cheng"] }, p with { Names = ["Juan Yen-Cheng", "阮彥誠"] }),
            "death before account opening" => (s with { AccountOpenedOn = new PartialDate(2015, 3, 2) }, p with { DateOfDeath = new PartialDate(2010, 6, 1) }),
            "model-read Profile" => (s, p with { Findings = [Findings.ModelRead] }),
            "legal-person customer" => (s with { PartyType = "法人" }, p),
            "entity record" => (s, p with { RecordType = "Company" }),
            _ => throw new ArgumentOutOfRangeException(nameof(cell), cell, null),
        };
        IReadOnlyList<NewsItem> news = cell switch
        {
            "news birth date differs" => [News("阮彥誠（1950年3月12日生）")],
            "news gender differs" => [News("阮彥誠（女）")],
            "stated age differs" => [News("阮彥誠（70歲）")],
            _ => [],
        };
        var r = IdentityDecisionPolicy.Decide(s, p, news, AsOf, matchWeight: NoThresholds);
        Assert.Equal((decision, row, hard, first), (r.Decision, r.Stage3Row, r.HardConflict, r.ReasonCodes[0]));
        if (first == Rule) Assert.Equal([Rule, Unique], r.ReasonCodes);
        else Assert.DoesNotContain(Rule, r.ReasonCodes);
    }

    [Fact]
    public void The_explanation_names_the_document_the_full_birth_date_and_the_differing_name()
    {
        var input = new CaseInput(Customer(), [new CandidateRow("阮彥誠", "1", null, false)], new Dictionary<string, SourceProfile> { ["1"] = Profile() },
            new Dictionary<string, IReadOnlyList<NewsItem>>(), []);
        var analysis = CaseAnalyzer.Analyze(input, asOf: AsOf);
        var hit = Assert.Single(ExplanationBuilder.Build(input, analysis).Hits);

        Assert.StartsWith("身分判斷：是同一人（MATCH），名單與受檢對象的證件號碼、類型及發證國相符（證件類型 PASSPORT（發證國 TW）號碼相符），完整出生日期相同，"
            + "姓名不完全相同（NOT_IDENTICAL_AFTER_NORMALIZATION（Jaro-Winkler 0.82，Levenshtein 1，DISSIMILAR））；", hit.Summary.Conclusion, StringComparison.Ordinal);
        Assert.Contains("系統判定身分，由人員決定處置。", hit.Summary.Conclusion, StringComparison.Ordinal);
        Assert.Equal([new EvidenceLine(EvidenceGroup.Document, ComparisonStatus.Exact, Strength.Unique, null), new EvidenceLine(EvidenceGroup.DateOfBirth, ComparisonStatus.Exact, Strength.High, null)],
            CaseViews.Hit("C1", 1, hit).DecisiveEvidence);
        // The DOCUMENT evidence's note is said in the conclusion only: a person's document row carries no note.
        Assert.Null(Assert.Single(hit.Comparison, r => r.Field == "證件號碼／統編").Note);
    }

    // A customer holding only a company registration has no document of a person: the contrast assumes none agreeing.
    [Fact]
    public void The_contrast_assumes_no_agreeing_document_for_a_customer_without_a_persons_document()
    {
        var (s, p) = (Customer() with { Document = new Document("REGISTRATION_NUMBER", "24536817", "TW") }, Profile() with { Documents = [] });
        var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf, matchWeight: NoThresholds);
        Assert.Equal((IdentityDecision.Review, (int?)Stage3Rows.PartialSupport), (r.Decision, r.Stage3Row));
        Assert.DoesNotContain(IdentityDecisionPolicy.Contrast(r, s, p, [], AsOf, matchWeight: NoThresholds), c => c is { Field: EvidenceGroup.Document, Assumption: Assumption.Agree });
    }

    [Fact]
    public void The_contrast_says_an_agreeing_document_would_conclude_this_rule()
    {
        var (s, p) = (Customer() with { Document = null }, Profile() with { Documents = [] });
        var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf, matchWeight: NoThresholds);
        Assert.Equal((IdentityDecision.Review, (int?)Stage3Rows.PartialSupport), (r.Decision, r.Stage3Row));
        var agree = Assert.Single(IdentityDecisionPolicy.Contrast(r, s, p, [], AsOf, matchWeight: NoThresholds), c => c is { Field: EvidenceGroup.Document, Assumption: Assumption.Agree });
        Assert.Equal((IdentityDecision.Match, (int?)null, Rule, $"若同類證件相符：身分判斷為證件與完整出生日期直接相符 {Rule}（MATCH）"),
            (agree.Decision, agree.Stage3Row, agree.ReasonCode, agree.Text));
    }
}
