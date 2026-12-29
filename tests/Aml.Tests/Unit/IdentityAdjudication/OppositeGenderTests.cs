using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(HardConflictGate), Rule = "identity-rules.md#opposite-genders")]
public class OppositeGenderTests
{
    private static readonly SourceProfile Woman = Listed() with { Gender = Gender.Female };
    private static readonly PartialDate[] SameYear = [new(1980)];

    public static TheoryData<string, ScreenedSubject, SourceProfile, IdentityDecision, string[]> Opposite() => new()
    {
        { "nothing else", Customer(), Woman, NoMatch, [GenderConflict] },
        { "birth year agrees (LOW)", Customer(), Woman with { DatesOfBirth = SameYear }, NoMatch, [GenderConflict] },
        { "no customer birth date", Customer() with { DateOfBirth = null }, Woman with { DatesOfBirth = SameYear }, NoMatch, [GenderConflict] },
        { "a suspect role date", Customer(), Woman with { Roles = [new ProfileRole("董事", "", new PartialDate(2010, 1))] }, NoMatch, [GenderConflict] },
        { "scattered Profile birth dates", Customer(), Woman with { DatesOfBirth = [new(1979, 1, 1), new(1960, 1, 1), new(1990, 1, 1)] }, NoMatch, [GenderConflict] },
        { "the calendar pattern",Customer(), Woman with { DatesOfBirth = [new(1969, 5, 20)] }, NoMatch, [GenderConflict] },
        { "a birth-date rule fires first", Customer(), Woman with { DatesOfBirth = [new(1970, 1, 2)] }, NoMatch, [FullDobConflict] },
        { "the calendar pattern, a woman against a man's record", Customer() with { Gender = Gender.Female, DateOfBirth = new(1981, 3, 5) }, ListedBorn(new PartialDate(1970, 3, 5)), NoMatch, [GenderConflict] },
        { "agreeing document (UNIQUE)", Customer() with { Identification = StatedId }, Woman with { Identifications = [StatedId] }, Review, [GenderConflict, SourceQualityDowngrade] },
        { "full birth date agrees (HIGH)", Customer(), Woman with { DatesOfBirth = [Born] }, Review, [GenderConflict, SourceQualityDowngrade] },
        { "unparseable Profile value", Customer(), Woman with { Findings = Found.Of("UNPARSEABLE:出生日期") }, Review, [GenderConflict, SourceQualityDowngrade] },
    };

    [Theory]
    [MemberData(nameof(Opposite))]
    public void A_profile_gender_opposite_to_the_customers_concludes_no_match(string beside, ScreenedSubject s, SourceProfile p, IdentityDecision decision, string[] reasons)
    {
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal((beside, decision, reasons[0], (int?)null), (beside, r.Decision, r.HardConflict, r.Stage3Row));
        Assert.Equal(reasons, r.ReasonCodes);
    }

    [Theory]
    [InlineData(null, Gender.Female, null, new[] { PartialSupportOnly, NoBilateralDirectIdentifier })]
    [InlineData(Gender.Male, null, null, new[] { PartialSupportOnly, NoBilateralDirectIdentifier })]
    [InlineData(Gender.Male, null, "張文華（女）涉嫌詐欺。", new[] { PartialSupportOnly, NewsGenderDifference, NoBilateralDirectIdentifier })]
    public void A_gender_missing_on_a_side_or_only_stated_never_concludes(Gender? own, Gender? listed, string? news, string[] reasons)
    {
        var r = IdentityDecisionPolicy.Decide(Customer() with { Gender = own }, ListedBorn(SameYear) with { Gender = listed }, news is null ? null : News(news));
        Assert.Equal((Review, null, Stage3Rows.PartialSupport), (r.Decision, r.HardConflict, r.Stage3Row));
        Assert.Equal(reasons, r.ReasonCodes);
    }

    [Fact]
    public void An_entity_record_never_reaches_the_rule()
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Woman with { RecordType = "Entity" });
        Assert.Equal((Review, null, (int?)null), (r.Decision, r.HardConflict, r.Stage3Row));
        Assert.Equal([NonPersonSubjectReview], r.ReasonCodes);
    }

    [Theory]
    [InlineData("ｍａｌｅ", Gender.Male)]
    [InlineData("man", null)]
    [InlineData("男生", null)]
    public void Only_the_listed_gender_spellings_are_read(string raw, Gender? read)
    {
        Assert.Equal(read, SourceValues.Gender(raw));
        var r = IdentityDecisionPolicy.Decide(Customer() with { Gender = Gender.Female }, Listed() with { Gender = SourceValues.Gender(raw) });
        Assert.Equal(read == Gender.Male ? (NoMatch, GenderConflict) : (Review, null), (r.Decision, r.HardConflict));
    }
}
