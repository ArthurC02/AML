using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(DirectDocumentBirthMatch))]
public class DirectDocumentBirthMatchTests
{
    private const string Rule = DirectDocumentBirthMatch.Reason;
    private const string ByName = DirectDocumentMatch.Reason;
    private const string Roman = "Juan Yen-Cheng";
    private const int Row2 = Stage3Rows.UniqueIdentifier;
    private const int Row3 = Stage3Rows.StrongSupport;
    private const int Row5 = Stage3Rows.PartialSupport;

    private static readonly ScreenedSubject S = Customer("阮彥澄") with { Identification = Passport };
    private static readonly SourceProfile P = Listed("阮彥誠") with { DatesOfBirth = [Born], Identifications = [Passport] };
    private static readonly PartialDate NewYear = new(1980, 1, 1);

    private static SourceProfile Births(params PartialDate[] births) => P with { DatesOfBirth = births };

    private static SourceProfile Holding(params PartyIdentification[] identifications) => P with { Identifications = identifications };

    private static (ScreenedSubject, SourceProfile) Both(PartyIdentification identification) => (S with { Identification = identification }, Holding(identification));

    private static (string, ScreenedSubject, SourceProfile, IdentityDecision, int?, string)[] Concluding() =>
    [
        ("minimal pair", S, P, Match, null, Rule),
        ("married surname in front", S with { Names = ["林美玲"], Gender = Gender.Female }, P with { Names = ["陳林美玲"], Gender = Gender.Female }, Match, null, Rule),
        ("legal name change", S, P with { Names = ["阮志豪"] }, Match, null, Rule),
        ("a romanised name one letter off", S with { Names = [Roman] }, P with { Names = ["Juan Yen-Chang"] }, Match, null, Rule),
        ("names EXACT", S, P with { Names = ["阮彥澄"] }, Match, null, ByName),
        ("romanisation variant", S with { Names = [Roman] }, P with { Names = ["Ruan Yancheng"] }, Match, null, ByName),
        ("Profile notes cut at the reader's limit", S, P with { Names = ["阮彥誠", "Juan Yen-Chang"], Findings = [Finding.NotesTruncated], Notes = Notes("Juan Yen-Chang was charged in 2005.") }, Match, null, Rule),
        ("a suspect Profile record, names EXACT", S, P with { Names = ["阮彥澄"], DateOfDeath = new(1900, 1, 1) }, Match, null, ByName),
    ];

    private static (string, ScreenedSubject, SourceProfile, IdentityDecision, int?, string)[] WithoutTheIdentification() =>
    [
        ("no customer document", S with { Identification = null }, P, Review, Row5, PartialSupportOnly),
        ("no Profile document", S, Holding(), Review, Row5, PartialSupportOnly),
        ("documents differ", S, Holding(Passport with { Number = "P00654321" }), Review, Stage3Rows.Conflict, DocumentIdentityConflict),
        ("document types differ", S, Holding(NationalId with { Number = Passport.Number }), Review, Row5, PartialSupportOnly),
        ("issuing countries differ", S, Holding(Passport with { IssuingCountry = "JP" }), Review, Row5, PartialSupportOnly),
        ("contradictory Profile national IDs", S, Holding(Passport, NationalId, NationalId with { Number = "A124556788" }), Review, null, SourceQualityDowngrade),
        ("a household card number", Both(new("FAMILY_CARD", "F0938271", "TW")).Item1, Both(new("FAMILY_CARD", "F0938271", "TW")).Item2, ProbableMatch, Row3, StrongSupportCombination),
        ("an unknown document type", Both(Passport with { Type = "MEMBERSHIP_CARD" }).Item1, Both(Passport with { Type = "MEMBERSHIP_CARD" }).Item2, ProbableMatch, Row3, StrongSupportCombination),
        ("passport number P0000000", Both(Passport with { Number = "P0000000" }).Item1, Both(Passport with { Number = "P0000000" }).Item2, Review, Row5, PartialSupportOnly),
    ];

    private static readonly (string, ScreenedSubject, SourceProfile, IdentityDecision, int?, string)[] Blocked =
    [
        ("Profile birth year only", S, Births(new PartialDate(1980)), ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("customer birth year only", S with { DateOfBirth = new(1980) }, P, ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("no Profile birth date", S, Births(), ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("birth dates a day apart", S, Births(new PartialDate(1980, 5, 21)), ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("a second Profile birth date", S, Births(Born, new(1981, 2, 3)), ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("a 1 January placeholder beside the agreeing date", S, Births(Born, new(1900, 1, 1)), ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("an unparseable customer birth date finding", S with { Findings = Found.Of("UNPARSEABLE:出生日期") }, P, ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("Profile birth date 11 years off on the same day", S, Births(new PartialDate(1969, 5, 20)), ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("1 January on both sides", S with { DateOfBirth = NewYear }, Births(NewYear), ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("a suspect Profile record", S, P with { DateOfDeath = new(1900, 1, 1) }, ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("an unparseable Profile value", S, P with { Findings = Found.Of("UNPARSEABLE:Address") }, ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("not deceased beside a date of death", S, P with { DateOfDeath = new(2020, 1, 1), Deceased = false }, Review, null, SourceQualityDowngrade),
        ("names in different scripts", S, P with { Names = [Roman] }, ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("no Profile name", S, P with { Names = ["N/A"] }, ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("nationalities differ", S, P with { Citizenship = ["JP"] }, ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("genders differ", S, P with { Gender = Gender.Female }, Review, null, GenderConflict),
        ("native names differ under agreeing romanised names", S with { Names = ["阮彥澄", Roman] }, P with { Names = [Roman, "阮彥誠"] }, ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("death before account opening", S with { AccountOpenedOn = new(2015, 3, 2) }, P with { DateOfDeath = new(2010, 6, 1) }, ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("model-read Profile", S, P with { Findings = [Finding.ModelRead] }, ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("legal-person customer", S with { PartyType = "法人" }, P, ProbableMatch, Row2, UniqueIdentifierAgreement),
        ("entity record", S, P with { RecordType = "Company" }, Review, null, NonPersonSubjectReview),
    ];

    public static TheoryData<string, ScreenedSubject, SourceProfile, IdentityDecision, int?, string> Pairs() => [.. Concluding(), .. WithoutTheIdentification(), .. Blocked];

    [Theory]
    [MemberData(nameof(Pairs))]
    public void The_rule_concludes_only_when_every_condition_holds(string pair, ScreenedSubject s, SourceProfile p, IdentityDecision decision, int? row, string first)
    {
        var r = IdentityDecisionPolicy.Decide(s, p, [], TestDates.AsOf, new(matchWeight: NoThresholds));
        Assert.Equal((pair, decision, row, first == GenderConflict ? first : null), (pair, r.Decision, r.Stage3Row, r.HardConflict));
        if (first == Rule) Assert.Equal([Rule, UniqueIdentifierAgreement], r.ReasonCodes);
        else Assert.Equal((first, false), (r.ReasonCodes[0], r.ReasonCodes.Contains(Rule)));
    }

    [Theory]
    [InlineData("阮彥誠（1950年3月12日生）")]
    [InlineData("阮彥誠（女）")]
    [InlineData("阮彥誠（70歲）")]
    public void A_differing_value_in_the_news_leaves_the_agreeing_document_at_row_2(string text)
    {
        var r = IdentityDecisionPolicy.Decide(S, P, [News(text)], TestDates.AsOf, new(matchWeight: NoThresholds));
        Assert.Equal((ProbableMatch, Row2, null, UniqueIdentifierAgreement), (r.Decision, r.Stage3Row, r.HardConflict, r.ReasonCodes[0]));
        Assert.DoesNotContain(Rule, r.ReasonCodes);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("REGISTRATION_NUMBER", false)]
    public void The_contrast_says_an_agreeing_document_would_conclude_only_for_a_document_of_a_person(string? type, bool said)
    {
        var (s, p) = (S with { Identification = type is null ? null : new(type, "24536817", "TW") }, Holding());
        var r = IdentityDecisionPolicy.Decide(s, p, [], TestDates.AsOf, new(matchWeight: NoThresholds));
        Assert.Equal((Review, Row5), (r.Decision, r.Stage3Row));
        var agree = DecisionContrast.Of(r, new(s, p, [], TestDates.AsOf), new(matchWeight: NoThresholds)).Where(c => c is { Field: EvidenceGroup.Document, Assumption: Assumption.Agree });
        Assert.Equal(said ? [(Match, null, Rule, $"若同類證件相符：身分判斷為證件與完整出生日期直接相符 {Rule}（MATCH）")] : [],
            agree.Select(c => (c.Decision, c.Stage3Row, c.ReasonCode, c.Text)));
    }
}
