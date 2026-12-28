using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Dates;
using static Aml.Tests.Unit.Cases.ScreenedPair;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(PepScope), typeof(DispositionPolicy))]
public class FormerPepTests
{
    private static SourceProfile Minister(params PartialDate?[] ends) => Profile("Politically Exposed Person") with
    {
        Roles = [.. ends.Select(to => new ProfileRole("部長", "某部", new PartialDate(2010), to))],
    };

    [Fact]
    public void inactive_pep_is_former_with_an_influence_check_and_still_hit()
    {
        var alert = Analyze(Profile("Politically Exposed Person", "Inactive PEP"));
        var pep = Assert.Single(alert.Conditions);
        Assert.Equal((ConditionStatus.Hit, "FORMER_PEP"), (pep.Status, pep.PepType));
        Assert.Contains(DispositionPolicy.FormerPepInfluence, alert.Disposition.PendingVerifications);
    }

    [Fact]
    public void the_rca_of_a_former_pep_gets_the_check()
    {
        var rca = Analyze(Profile("Relative or Close Associate (RCA)", "Spouse of Former PEP"));
        Assert.Equal("PEP_FAMILY", Assert.Single(rca.Conditions).PepType);
        Assert.Contains(DispositionPolicy.FormerPepInfluence, rca.Disposition.PendingVerifications);

        Assert.DoesNotContain(DispositionPolicy.FormerPepInfluence, Analyze(Profile("Politically Exposed Person")).Disposition.PendingVerifications);
    }

    [Theory]
    [InlineData(2026, null, null, false)]
    [InlineData(2026, 10, null, true)]
    [InlineData(2026, 11, 3, true)]
    [InlineData(2026, 11, 4, false)]
    public void a_role_has_ended_only_when_its_end_date_lies_before_the_analysis_date(int year, int? month, int? day, bool former) =>
        Assert.Equal(former, PepScope.IsFormerPep(Minister(new PartialDate(year, month, day)), ownRoles: true, new DateOnly(2026, 11, 4)));

    [Fact]
    public void the_analysis_takes_its_date_from_the_caller_not_the_machine_clock()
    {
        var profile = Minister(new PartialDate(2026, 6, 30));
        var before = Analyze(profile, asOf: new DateOnly(2026, 6, 30));
        var after = Analyze(profile, asOf: new DateOnly(2026, 7, 1));
        Assert.Equal((null, "FORMER_PEP"), (Assert.Single(before.Conditions).PepType, Assert.Single(after.Conditions).PepType));
        Assert.DoesNotContain(DispositionPolicy.FormerPepInfluence, before.Disposition.PendingVerifications);
        Assert.Contains(DispositionPolicy.FormerPepInfluence, after.Disposition.PendingVerifications);
    }

    [Fact]
    public void a_pep_with_one_ended_and_one_current_role_is_not_former()
    {
        var asOf = new DateOnly(2026, 11, 4);
        bool Former(params PartialDate?[] ends) => PepScope.IsFormerPep(Minister(ends), ownRoles: true, asOf);

        Assert.False(Former(new PartialDate(2014), null));
        Assert.False(Former(new PartialDate(2014), new PartialDate(2030)));
        Assert.True(Former(new PartialDate(2014), new PartialDate(2018)));
    }

    [Fact]
    public void A_former_subcategory_outside_pep_and_rca_categories_makes_no_former_pep() =>
        Assert.False(PepScope.IsFormerPep(ForeignProfile(new SourceCategory("Special Interest Person (SIP)", "Former Employee Fraud")), ownRoles: false, new DateOnly(2026, 11, 4)));

    [Fact]
    public void One_former_subcategory_among_several_makes_a_former_pep() =>
        Assert.True(PepScope.IsFormerPep(ForeignProfile(Pep, new SourceCategory("Relative or Close Associate (RCA)", "Former PEP")), ownRoles: false, new DateOnly(2026, 11, 4)));

    [Theory]
    [InlineData(ConditionStatus.Hit, true)]
    [InlineData(ConditionStatus.NotHit, false)]
    public void Former_pep_influence_needs_the_pep_condition_raised(ConditionStatus pep, bool check) =>
        Assert.Equal(check, PendingVerifications(ForeignProfile(new SourceCategory("Politically Exposed Person", "Former PEP")),
            Condition(ListType.Pep, pep), Condition(ListType.AdverseMedia)).Contains(DispositionPolicy.FormerPepInfluence));

    [Fact]
    public void An_rca_whose_own_roles_ended_is_no_former_pep_influence() =>
        Assert.DoesNotContain(DispositionPolicy.FormerPepInfluence, PendingVerifications(ForeignProfile(Spouse) with
        {
            Roles = [new ProfileRole("董事", "宏遠投資股份有限公司", new PartialDate(1990), new PartialDate(2000))],
        }, Condition(ListType.Rca)));

    private static IReadOnlyList<string> PendingVerifications(SourceProfile p, params SourceCondition[] conditions) =>
        DispositionPolicy.Recommend(new(Subject("TW"), p, conditions, HasNews: false), Identity(), TestDates.AsOf).PendingVerifications;
}
