using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Core.Cases.Conditions.ConditionStatus;
using static Aml.Tests.Unit.Cases.ScreenedPair;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(SourceConditions), typeof(AssessmentPolicy), Rule = "list-conditions.md#flags-and-category")]
public class FlagAndCategoryTests
{
    private static readonly SourceCategory Fraud = new("Special Interest Person (SIP)", "Fraud");
    private static readonly SourceCategory Unmapped = new("Special Interest Person (SIP)", null);

    [Theory]
    [InlineData(FlagValue.No, NotHit, "")]
    [InlineData(FlagValue.Yes, Unknown, SourceConditions.BlacklistTypeUndecided)]
    [InlineData(FlagValue.Unparseable, Unknown, SourceConditions.FlagUnparseable)]
    public void An_unmapped_category_keeps_its_unknown_condition_beside_the_blacklist_flag(FlagValue blacklist, ConditionStatus flagStatus, string flagCode) =>
        Assert.Equal([(ListType.Unknown, flagStatus, ConditionBasis.Flag, flagCode), (ListType.Unknown, Unknown, ConditionBasis.Unmapped, SourceConditions.UnmappedCategory)],
            Determine(Profile(Unmapped), Flags(blacklist: blacklist)).Select(c => (c.Type, c.Status, c.Basis, string.Join(",", c.ReasonCodes))));

    private const string NotConfirmedAndConflict = SourceConditions.SanctionMeasureNotConfirmed + "," + SourceConditions.FlagCategoryConflict;

    [Theory]
    [InlineData("SDN Sanctions List", "Active", Unknown, SourceConditions.FlagCategoryConflict)]
    [InlineData("聯合國安理會制裁名單", "Active", Unknown, SourceConditions.FlagCategoryConflict)]
    [InlineData("specially designated nationals", "ACTIVE", Unknown, SourceConditions.FlagCategoryConflict)]
    [InlineData("SDN Sanctions List", "", Unknown, NotConfirmedAndConflict)]
    [InlineData("SDN Sanctions List", "Listed", Unknown, NotConfirmedAndConflict)]
    [InlineData("SDN Sanctions List", " delisted ", NotHit, SourceConditions.SanctionMeasureNotConfirmed)]
    [InlineData("聯合國安理會制裁名單", "已除名", NotHit, SourceConditions.SanctionMeasureNotConfirmed)]
    [InlineData("聯合國安理會制裁名單", "解除", NotHit, SourceConditions.SanctionMeasureNotConfirmed)]
    public void Blacklist_no_clears_a_sanction_entry_only_when_its_status_says_it_is_no_longer_in_force(string list, string status, ConditionStatus expected, string codes)
    {
        var c = Assert.Single(Determine(Profile() with { OfficialList = new("OFAC", list, status, null) }, Flags(blacklist: FlagValue.No)));
        Assert.Equal((ListType.Sanction, expected, codes), (c.Type, c.Status, string.Join(",", c.ReasonCodes)));
    }

    [Theory]
    [InlineData("Delisted", FlagValue.Missing, Unknown, SourceConditions.OfficialListEntryNotActive)]
    [InlineData("Inactive", FlagValue.Yes, Unknown, SourceConditions.OfficialListEntryNotActive + "," + SourceConditions.FlagCategoryConflict)]
    [InlineData("Delisted", FlagValue.No, NotHit, SourceConditions.OfficialListEntryNotActive + "," + SourceConditions.FlagCategoryConflict)]
    [InlineData("ACTIVE ", FlagValue.Missing, Hit, "")]
    [InlineData("  ", FlagValue.Missing, Hit, "")]
    [InlineData(null, FlagValue.Missing, Hit, "")]
    public void An_official_list_entry_that_is_not_active_is_unknown(string? status, FlagValue blacklist, ConditionStatus expected, string code)
    {
        var p = Profile(new SourceCategory("Official List", null)) with { OfficialList = status is null ? null : new("MJIB", "Debarment", status, null) };
        var c = Assert.Single(Determine(p, Flags(blacklist: blacklist)));
        Assert.Equal((ListType.OtherOfficialList, expected, code), (c.Type, c.Status, string.Join(",", c.ReasonCodes)));
    }

    [Fact]
    public void Blacklist_yes_on_a_sanction_entry_carries_no_undecided_code()
    {
        var c = Assert.Single(Determine(Profile() with { OfficialList = new("OFAC", "SDN Sanctions List", "Active", null) }, Flags(blacklist: FlagValue.Yes)));
        Assert.Equal((ListType.Sanction, Hit), (c.Type, c.Status));
        Assert.Empty(c.ReasonCodes);
    }

    [Theory]
    [InlineData("Wanted Persons", "Active", ListType.OfficialWantedList, LegalStage.Wanted, StageBasis.OfficialWantedList)]
    [InlineData("Debarment", "Active", ListType.OtherOfficialList, LegalStage.Unknown, null)]
    [InlineData("Wanted Persons", "Inactive", ListType.OtherOfficialList, LegalStage.Unknown, null)]
    public void Blacklist_yes_takes_its_type_from_the_official_list_entry(string list, string status, ListType type, LegalStage stage, string? basis)
    {
        var c = Assert.Single(Determine(Profile() with { OfficialList = new("MJIB", list, status, null) }, Flags(blacklist: FlagValue.Yes)));
        Assert.Equal((type, stage, basis), (c.Type, c.LegalStage, c.LegalStageBasis));
    }

    [Theory]
    [InlineData(null, FlagValue.Yes, "Debarment/Delisted", "Debarment/Active", ListType.OtherOfficialList, Hit)]
    [InlineData(null, FlagValue.Yes, "Sanctions List/Delisted", "Debarment/Active", ListType.OtherOfficialList, Hit)]
    [InlineData(null, FlagValue.Yes, "Sanctions List/Active", "Wanted Persons/Active", ListType.Sanction, Hit)]
    [InlineData(null, FlagValue.Yes, "Debarment/Active", "Wanted Persons/Active", ListType.OfficialWantedList, Hit)]
    [InlineData(null, FlagValue.No, "Debarment/Active", "Sanctions List/Listed", ListType.Sanction, Unknown)]
    [InlineData(null, FlagValue.No, "Debarment/Active", "Sanctions List/Delisted", ListType.Sanction, NotHit)]
    [InlineData("Sanctions Lists", FlagValue.Missing, "SDN List/Delisted", "SDN List/Active", ListType.Sanction, Hit)]
    [InlineData("Official List", FlagValue.Missing, "Debarment/Delisted", "Debarment/Active", ListType.OtherOfficialList, Hit)]
    public void Of_several_official_list_rows_the_most_severe_decides(string? category, FlagValue blacklist, string one, string other, ListType type, ConditionStatus status)
    {
        static OfficialListEntry Row(string row) => new("MJIB", row.Split('/')[0], row.Split('/')[1], null);
        var p = category is null ? Profile() : Profile(new SourceCategory(category, null));
        foreach (var (first, second) in new[] { (one, other), (other, one) })
        {
            var c = Assert.Single(Determine(p with { OfficialList = Row(first), FurtherOfficialLists = [Row(second)] }, Flags(blacklist: blacklist)));
            Assert.Equal((type, status), (c.Type, c.Status));
        }
    }

    [Fact]
    public void Blacklist_yes_on_an_official_list_category_is_other_official_list() =>
        Assert.Equal(ListType.OtherOfficialList,
            Assert.Single(Determine(Profile(new SourceCategory("Exclusion List", null)), Flags(blacklist: FlagValue.Yes))).Type);

    [Fact]
    public void Adverse_news_yes_adds_an_adverse_media_condition_from_the_flag() =>
        Assert.Equal([(ListType.AdverseMedia, Hit, ConditionBasis.Flag), (ListType.Pep, Hit, ConditionBasis.CategoryMapping)],
            Determine(Profile(Pep), Flags(adverse: FlagValue.Yes)).Select(c => (c.Type, c.Status, c.Basis)));

    [Fact]
    public void Is_rca_alone_adds_an_rca_condition()
    {
        var c = Assert.Single(Determine(Profile(), ListFlags.None with { Rca = FlagValue.Yes }));
        Assert.Equal((ListType.Rca, Hit), (c.Type, c.Status));
        Assert.Equal([SourceConditions.FlagIsRca], c.ReasonCodes);
    }

    [Theory]
    [InlineData("nothing given", ListType.Unknown, Unknown, ConditionBasis.Unmapped, SourceConditions.UnmappedCategory, ScreeningAssessment.Review, ScreeningAssessment.NoHit)]
    [InlineData("Is RCA? = NO only", ListType.Unknown, Unknown, ConditionBasis.Unmapped, SourceConditions.UnmappedCategory, ScreeningAssessment.Review, ScreeningAssessment.NoHit)]
    [InlineData("Is RCA? = NO beside an official entry without a category", ListType.Unknown, Unknown, ConditionBasis.Unmapped, SourceConditions.UnmappedCategory, ScreeningAssessment.Review, ScreeningAssessment.NoHit)]
    [InlineData("Is RCA? = NO beside a readable category", ListType.Pep, Hit, ConditionBasis.CategoryMapping, "", ScreeningAssessment.Review, ScreeningAssessment.NoHit)]
    [InlineData("Is RCA? unreadable beside an RCA category", ListType.Rca, Hit, ConditionBasis.CategoryMapping, "", ScreeningAssessment.Review, ScreeningAssessment.NoHit)]
    [InlineData("PEP = NO only", ListType.Pep, NotHit, ConditionBasis.Flag, "", ScreeningAssessment.NotApplicable, ScreeningAssessment.NotApplicable)]
    public void A_profile_without_any_decided_condition_is_unknown(string cell, ListType type, ConditionStatus status, ConditionBasis basis, string code,
        ScreeningAssessment inReview, ScreeningAssessment noMatch)
    {
        var (p, flags) = cell switch
        {
            "nothing given" => (Profile(), Flags()),
            "Is RCA? = NO only" => (Profile(), Flags(rca: FlagValue.No)),
            "Is RCA? = NO beside an official entry without a category" => (Profile() with { OfficialList = new("OFAC", "SDN Sanctions List", "Active", null) }, Flags(rca: FlagValue.No)),
            "Is RCA? = NO beside a readable category" => (Profile(Pep), Flags(rca: FlagValue.No)),
            "Is RCA? unreadable beside an RCA category" => (Profile(Spouse), Flags(rca: FlagValue.Unparseable)),
            "PEP = NO only" => (Profile(), Flags(pep: FlagValue.No)),
            _ => throw new ArgumentOutOfRangeException(nameof(cell), cell, null),
        };
        var conditions = Determine(p, flags);
        var c = Assert.Single(conditions);
        Assert.Equal((type, status, basis, code), (c.Type, c.Status, c.Basis, string.Join(",", c.ReasonCodes)));
        Assert.Equal((inReview, noMatch), (AssessmentPolicy.Assess(conditions, Identity()).Result, AssessmentPolicy.Assess(conditions, Identity(IdentityDecision.NoMatch)).Result));
    }

    [Fact]
    public void A_profile_with_every_list_flag_no_and_no_category_is_not_applicable()
    {
        var conditions = Determine(Profile(), Flags(FlagValue.No, FlagValue.No, FlagValue.No, FlagValue.No));
        Assert.Equal([(ListType.Pep, NotHit), (ListType.Unknown, NotHit), (ListType.AdverseMedia, NotHit)], conditions.Select(c => (c.Type, c.Status)));
        Assert.Equal(ScreeningAssessment.NotApplicable, AssessmentPolicy.Assess(conditions, Identity()).Result);
    }

    [Fact]
    public void An_unmapped_category_is_no_flag_category_conflict() =>
        Assert.Equal([(ListType.Pep, ""), (ListType.Unknown, SourceConditions.UnmappedCategory)],
            Determine(Profile(Unmapped), Flags(pep: FlagValue.No)).Select(c => (c.Type, string.Join(",", c.ReasonCodes))));

    [Fact]
    public void A_flag_no_against_one_of_two_categories_is_a_conflict() =>
        Assert.All(Determine(Profile(Pep, Fraud), Flags(pep: FlagValue.No)), c => Assert.Equal([SourceConditions.FlagCategoryConflict], c.ReasonCodes));

    [Fact]
    public void A_flag_yes_matching_the_category_is_no_conflict_even_beside_another_flag_no() =>
        Assert.All(Determine(Profile(Pep), Flags(pep: FlagValue.Yes, adverse: FlagValue.No)), c => Assert.Empty(c.ReasonCodes));

    [Theory]
    [InlineData("Sanctions Lists", "SDN List", "Delisted", FlagValue.Yes, ListType.Sanction, Unknown, NotConfirmedAndConflict)]
    [InlineData("Sanctions Lists", "SDN List", "Active", FlagValue.Yes, ListType.Sanction, Hit, "")]
    [InlineData("Sanctions Lists", "SDN List", "Delisted", FlagValue.Missing, ListType.Sanction, Unknown, SourceConditions.SanctionMeasureNotConfirmed)]
    [InlineData("Official List", "Wanted Persons", "Active", FlagValue.Yes, ListType.OfficialWantedList, Hit, "")]
    public void Blacklist_yes_conflicts_with_a_category_whose_entry_makes_no_hit(string category, string list, string status, FlagValue blacklist, ListType type, ConditionStatus expected, string codes)
    {
        var p = Profile(new SourceCategory(category, null)) with { OfficialList = new("OFAC", list, status, null) };
        var c = Assert.Single(Determine(p, Flags(blacklist: blacklist)));
        Assert.Equal((type, expected, codes), (c.Type, c.Status, string.Join(",", c.ReasonCodes)));
    }

    [Fact]
    public void A_category_without_a_hit_marks_every_condition_of_the_profile() =>
        Assert.All(Determine(Profile(Pep, new SourceCategory("Sanctions Lists", null)), Flags(pep: FlagValue.Yes, blacklist: FlagValue.Yes)),
            c => Assert.Contains(SourceConditions.FlagCategoryConflict, c.ReasonCodes));

    [Fact]
    public void Is_rca_no_alone_marks_only_the_rca_condition()
    {
        var conditions = Determine(Profile(Pep, Spouse), Flags(rca: FlagValue.No));
        Assert.Empty(conditions.Single(c => c.Type == ListType.Pep).ReasonCodes);
        var rca = conditions.Single(c => c.Type == ListType.Rca);
        Assert.Equal((Unknown, SourceConditions.FlagCategoryConflict), (rca.Status, Assert.Single(rca.ReasonCodes)));
    }

    private static SourceProfile Profile(params SourceCategory[] categories) => ForeignProfile(categories);

    private static IReadOnlyList<SourceCondition> Determine(SourceProfile p, ListFlags? flags = null) =>
        SourceConditions.Determine(p, null, TestDates.AsOf, flags);
}
