using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.Cases.Txt;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// Identity evidence on Golden Cases: GC-01 stays NO_MATCH, and an occupation without an employer is not comparable and
/// keeps GC-11 at row 4.
/// </summary>
[Integration(typeof(CaseAnalyzer), typeof(TxtCaseReader))]
public class IdentityEvidenceGoldenTests
{
    private static ScreenedSubject Subject(PartialDate? dob = null, Gender gender = Gender.Male) =>
        new(SubjectRole.Customer, null, ["張文華"], gender, dob ?? new PartialDate(1980, 5, 20), ["TW"],
            null, null, null, null, [], []);

    private static SourceProfile Profile(params PartialDate[] dobs) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], dobs, ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], [], null, [], []);

    // Source-quality downgrade.

    [Fact]
    public void GC_01_stays_no_match()
    {
        var a = CaseAnalyzer.Analyze(TxtCaseReader.Read(GoldenCaseFiles.Folder("GC-01")), TestDates.AsOf);
        Assert.All(a.Hits, h => Assert.Equal(IdentityDecision.NoMatch, h.Identity.Decision));
        Assert.All(a.Hits, h => Assert.DoesNotContain(ReasonCodes.SourceQualityDowngrade, h.Identity.ReasonCodes));
    }

    // Employment and document comparability.

    [Fact]
    public void Occupation_without_employer_is_not_comparable_and_keeps_gc_11_at_row_4()
    {
        var input = TxtCaseReader.Read(GoldenCaseFiles.Folder("GC-11"));
        var hit = CaseAnalyzer.Analyze(input, TestDates.AsOf).Hits[0];
        Assert.NotNull(input.Subject.Occupation);
        var profile = hit.Profile with { Roles = [new ProfileRole("業務經理", "和平商業銀行", new PartialDate(2020))] };
        var r = IdentityDecisionPolicy.Decide(input.Subject, profile);
        Assert.Equal((SubjectMissing, EvidenceBuilder.NotComparable),
            (r.Evidence[EvidenceGroup.Employment].Status, r.Evidence[EvidenceGroup.Employment].Detail));
        Assert.Equal((4, IdentityDecision.ProbableMatch), (r.Stage3Row, r.Decision));
    }

    // Gender conflict.

    private static readonly Document NationalId = new("TW_NATIONAL_ID", "A123456789", "TW");

    // User, 2026-11-28: the Profile's own gender opposite to the customer's is a validated hard conflict (NO_MATCH), downgraded
    // to REVIEW by HIGH or UNIQUE support or an unparseable Profile value; a gender stated next to the name in news never concludes.
    public static TheoryData<string, ScreenedSubject, SourceProfile, string?, IdentityDecision, string?, int?, string[]> GenderCells() => new()
    {
        { "opposite, nothing else", Subject(), Profile() with { Gender = Gender.Female }, null,
            IdentityDecision.NoMatch, ReasonCodes.GenderConflict, null, [ReasonCodes.GenderConflict] },
        { "opposite, birth year agrees (LOW)", Subject(), Profile(new PartialDate(1980)) with { Gender = Gender.Female }, null,
            IdentityDecision.NoMatch, ReasonCodes.GenderConflict, null, [ReasonCodes.GenderConflict] },
        { "opposite, customer without DOB", Subject() with { DateOfBirth = null }, Profile(new PartialDate(1980)) with { Gender = Gender.Female }, null,
            IdentityDecision.NoMatch, ReasonCodes.GenderConflict, null, [ReasonCodes.GenderConflict] },
        { "opposite, suspect role date (no organization)", Subject(), Profile() with { Gender = Gender.Female, Roles = [new ProfileRole("董事", "", new PartialDate(2010, 1))] }, null,
            IdentityDecision.NoMatch, ReasonCodes.GenderConflict, null, [ReasonCodes.GenderConflict] },
        { "opposite, agreeing document (UNIQUE)", Subject() with { Document = NationalId }, Profile() with { Gender = Gender.Female, Documents = [NationalId] }, null,
            IdentityDecision.Review, ReasonCodes.GenderConflict, null, [ReasonCodes.GenderConflict, ReasonCodes.SourceQualityDowngrade] },
        { "opposite, full DOB agrees (HIGH)", Subject(), Profile(new PartialDate(1980, 5, 20)) with { Gender = Gender.Female }, null,
            IdentityDecision.Review, ReasonCodes.GenderConflict, null, [ReasonCodes.GenderConflict, ReasonCodes.SourceQualityDowngrade] },
        { "opposite, unparseable Profile value", Subject(), Profile() with { Gender = Gender.Female, Findings = ["UNPARSEABLE:出生日期"] }, null,
            IdentityDecision.Review, ReasonCodes.GenderConflict, null, [ReasonCodes.GenderConflict, ReasonCodes.SourceQualityDowngrade] },
        { "opposite, a birth-date rule fires first", Subject(), Profile(new PartialDate(1970, 1, 2)) with { Gender = Gender.Female }, null,
            IdentityDecision.NoMatch, ReasonCodes.FullDobConflict, null, [ReasonCodes.FullDobConflict] },
        { "customer gender missing", Subject() with { Gender = null }, Profile(new PartialDate(1980)) with { Gender = Gender.Female }, null,
            IdentityDecision.Review, null, 5, [ReasonCodes.PartialSupportOnly, ReasonCodes.NoBilateralDirectIdentifier] },
        { "Profile gender missing", Subject(), Profile(new PartialDate(1980)) with { Gender = null }, null,
            IdentityDecision.Review, null, 5, [ReasonCodes.PartialSupportOnly, ReasonCodes.NoBilateralDirectIdentifier] },
        { "news states the opposite, Profile gender missing", Subject(), Profile(new PartialDate(1980)) with { Gender = null }, "張文華（女）涉嫌詐欺。",
            IdentityDecision.Review, null, 5, [ReasonCodes.PartialSupportOnly, ReasonCodes.NewsGenderDifference, ReasonCodes.NoBilateralDirectIdentifier] },
        { "entity record", Subject(), Profile() with { Gender = Gender.Female, RecordType = "Entity" }, null,
            IdentityDecision.Review, null, null, [ReasonCodes.NonPersonSubjectReview] },
    };

    // Stated ages and adult-only titles.
}
