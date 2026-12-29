using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(HardConflictGate), Rule = "identity-rules.md#two-year-conflict-on-stated-values")]
public class StatedValueConflictTests
{
    private const string Page = "WEB:P1-1";
    private const string Judgment = "JY:TPDM,115,金訴,1,20260615,1-1";
    private const string ListProfile = "DJ:1";
    private static readonly PartialDate On = new(2026, 5, 20);

    private static SourceProfile Person(string source, string born = "") => source == ListProfile
        ? ListedBorn(Dates(born)) : Listed() with { ProfileKey = ProfileKey.Of(source), Gender = null, Citizenship = [], Categories = [] };

    [Theory]
    [InlineData(Page, "張文華（男，民國71年5月20日生）涉嫌詐欺。", null, 6)]
    [InlineData(Page, "張文華（男，民國71年5月21日生）涉嫌詐欺。", null, null)]
    [InlineData(Page, "張文華（男，民國67年5月19日生）涉嫌詐欺。", null, null)]
    [InlineData(Page, "張文華（男，67年次）涉嫌詐欺。", null, 6)]
    [InlineData(Page, "張文華（男，66年次）涉嫌詐欺。", null, null)]
    [InlineData(Page, "張文華（48歲）涉嫌詐欺。", "2026-05-20", 6)]
    [InlineData(Page, "張文華（49歲）涉嫌詐欺。", "2026-05-20", null)]
    [InlineData(Page, "張文華（44歲）涉嫌詐欺。", "2026-05-20", 6)]
    [InlineData(Page, "張文華（43歲）涉嫌詐欺。", "2026-05-20", null)]
    [InlineData(Page, "張文華（60歲）涉嫌詐欺。", null, 6)]
    [InlineData(Page, "張文華時年60歲涉嫌詐欺。", "2026-05-20", 6)]
    [InlineData(Page, "張文華（36歲）於2016年間涉嫌詐欺，十年後案件仍未審結。", "2026-05-20", null)]
    [InlineData(Page, "張文華（男，民國60年1月1日生）涉嫌詐欺。張文華（46歲）否認。", "2026-05-20", 1)]
    [InlineData(Page, "張文華（男，民國60年1月1日生）涉嫌詐欺。張文華（46歲）否認。", null, null)]
    [InlineData(ListProfile, "張文華（49歲）涉嫌詐欺。", "2026-05-20", null)]
    [InlineData(ListProfile, "張文華（男，民國67年5月19日生）涉嫌詐欺。", null, null)]
    [InlineData(ListProfile, "张文华（49岁）涉嫌诈欺。", "2026-05-20", null)]
    [InlineData(Page, "張文华（男，民国67年5月19日生）涉嫌诈欺。", null, null)]
    [InlineData(Page, "张文华（男，民国71年5月20日生）涉嫌诈欺。", null, 6)]
    [InlineData(ListProfile, "張文華（48歲）涉嫌詐欺。", "2026-05-20", 6)]
    [InlineData(ListProfile, "張文華（60歲）涉嫌詐欺。", null, 6)]
    [InlineData(ListProfile, "張文華（男，民國60年5月20日生）涉嫌詐欺。另一名張文華（男，民國50年3月3日生）遭通緝。", null, null)]
    [InlineData(ListProfile, "張文華（男，民國70年1月1日生）涉嫌詐欺。另一名張文華（男，民國50年3月3日生）遭通緝。", null, 1)]
    [InlineData(ListProfile, "張文華（男，民國71年5月20日生）涉嫌詐欺。", null, 6)]
    [InlineData(ListProfile, "張文華（男，民國70年5月20日生）涉嫌詐欺。張文華（60歲）否認。", "2026-05-20", 1)]
    [InlineData(ListProfile, "張文華（49歲）涉嫌詐欺。", "2026-05-20", 1, "1980-05-20")]
    [InlineData(ListProfile, "張文華（49歲）涉嫌詐欺。", "2026-05-20", 1, "1981-01-01")]
    [InlineData(ListProfile, "張文華（49歲）涉嫌詐欺。", "2026-05-20", 1, "1979-01-01,1960-01-01,1990-01-01")]
    public void Every_comparable_stated_value_more_than_two_years_off_concludes_no_match(string source, string text, string? published, int? row, string profileBorn = "")
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Person(source, profileBorn), News(text) with { PublishedOn = Date(published) });
        Assert.Equal(row is null ? (StatedDobConflict, NoMatch) : (null, Review), (r.HardConflict, r.Decision));
        Assert.Equal(row, r.Stage3Row);
        Assert.DoesNotContain(r.Evidence.Values, e => e.IsSupport && e.Group is EvidenceGroup.StatedAge or EvidenceGroup.StatedBirthDate);
        if (profileBorn.Split(',').Length == 3) Assert.Equal(Findings.ProfileMultipleDob, r.Evidence[EvidenceGroup.DateOfBirth].Detail);
    }

    [Theory]
    [InlineData("71年5月20日", StatedBirthDateWithinTolerance, null, Review)]
    [InlineData("71年5月21日", NewsBirthDateDifference, StatedDobConflict, NoMatch)]
    public void A_judgments_stated_birth_date_is_compared_as_a_documents(string born, string detail, string? hard, IdentityDecision decision)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Person(Judgment), News($"張文華（男，民國{born}生）涉嫌詐欺。") with { PublishedOn = null });
        Assert.Equal((detail, hard, decision), (r.Evidence[EvidenceGroup.StatedBirthDate].Detail, r.HardConflict, r.Decision));
    }

    [Theory]
    [InlineData("被告張文華(1)涉嫌詐欺遭起訴。", null)]
    [InlineData("張文華（0歲）涉嫌詐欺。", "UNPARSEABLE:statedAge")]
    [InlineData("張文華（200歲）涉嫌詐欺。", "UNPARSEABLE:statedAge")]
    public void On_a_page_a_number_that_is_not_an_age_is_missing_and_concludes_nothing(string text, string? finding)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Person(Page), News(text, new(2026, 1, 10)));
        Assert.False(r.Evidence.ContainsKey(EvidenceGroup.StatedAge));
        Assert.Equal((null, Review, Stage3Rows.NoSupport, finding), (r.HardConflict, r.Decision, r.Stage3Row, r.Findings?.Single()));
    }

    [Fact]
    public void Without_a_customer_birth_date_a_page_value_concludes_nothing()
    {
        var r = IdentityDecisionPolicy.Decide(Customer() with { DateOfBirth = null }, Person(Page), News("張文華（男，民國50年1月1日生）涉嫌詐欺。", On));
        Assert.Equal((null, Review), (r.HardConflict, r.Decision));
    }

    [Fact]
    public void The_gate_reads_the_stated_age_of_the_item_it_is_given() =>
        Assert.Equal(StatedDobConflict, HardConflictGate.Check(Customer(), Listed(), News("被告張文華（20歲）涉嫌詐欺。")));

    [Fact]
    public void A_near_and_a_far_birth_date_none_agreeing_give_the_difference_first()
    {
        var text = "張文華（男，民國70年1月1日生）涉嫌詐欺。另一名張文華（男，民國50年3月3日生）遭通緝。";
        Assert.Equal(NewsBirthDateDifference, IdentityDecisionPolicy.Decide(Customer(), Listed(), News(text) with { PublishedOn = null }).ReasonCodes[0]);
    }

    [Theory]
    [InlineData("張文華（男，民國91年2月28日生）涉嫌詐欺。", null, false)]
    [InlineData("張文華（男，民國91年3月1日生）涉嫌詐欺。", null, true)]
    [InlineData("張文華（男，民國87年3月1日生）涉嫌詐欺。", null, false)]
    [InlineData("張文華（男，民國87年2月28日生）涉嫌詐欺。", null, true)]
    [InlineData("張文華（23歲）涉嫌詐欺。", "2026-02-27", false)]
    [InlineData("張文華（23歲）涉嫌詐欺。", "2026-02-28", true)]
    [InlineData("張文華（28歲）涉嫌詐欺。", "2026-03-01", false)]
    [InlineData("張文華（28歲）涉嫌詐欺。", "2026-02-28", true)]
    public void A_29_february_customer_is_two_years_from_28_february_by_birth_date_and_by_age(string text, string? published, bool concludes)
    {
        var r = IdentityDecisionPolicy.Decide(Customer() with { DateOfBirth = new PartialDate(2000, 2, 29) }, Person(Page), News(text) with { PublishedOn = Date(published) });
        Assert.Equal(concludes ? (StatedDobConflict, NoMatch) : (null, Review), (r.HardConflict, r.Decision));
    }

    [Theory]
    [InlineData("陳大華|志明", "林志明（30歲）涉嫌詐欺。", false)]
    [InlineData("陳大華|志明", "林志明（男，民國50年1月1日生）涉嫌詐欺。", false)]
    [InlineData("陳大華|志明", "陳大華（30歲）涉嫌詐欺。", true)]
    [InlineData("陳大華|志明", "陳大華（男，民國50年1月1日生）涉嫌詐欺。", true)]
    [InlineData("陳大華|Hua", "Chang Wen-Hua, aged 30, was charged.", false)]
    [InlineData("陳大華|Wen-Hua Chang", "Wen-Hua Chang, aged 30, was charged.", true)]
    [InlineData("陳大華|志明", "林志明（46歲）涉嫌詐欺。陳大華（男，民國50年1月1日生）遭通緝。", false)]
    [InlineData("陳大華|志明", "林志明（46歲）涉嫌詐欺。陳大華（30歲）遭通緝。", false)]
    [InlineData("陽大華", "歐陽大華（30歲）涉嫌詐欺。", false)]
    [InlineData("陳大華|林姓男子", "林姓男子（30歲）涉嫌詐欺。", false)]
    [InlineData("陳大華|歐陽○明", "歐陽○明（30歲）涉嫌詐欺。", false)]
    [InlineData("張文●華", "張文●華（20歲）涉嫌詐欺。", false)]
    [InlineData("歐陽志明", "歐陽志明（30歲）涉嫌詐欺。", true)]
    public void Only_a_value_read_next_to_a_full_name_form_concludes(string names, string text, bool concludes)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Listed(names.Split('|')), News(text, On));
        Assert.Equal(concludes ? (StatedDobConflict, null) : (null, Stage3Rows.Conflict), (r.HardConflict, r.Stage3Row));
    }

    public static TheoryData<SourceProfile> Doubted => new()
    {
        Listed() with { Findings = [Finding.Of(Findings.Unparseable, "出生日期")] },
        Listed() with { Roles = [new ProfileRole("董事", "", new PartialDate(2010, 1))] },
        Listed() with { Roles = [new ProfileRole("董事", Org, new PartialDate(2010))] },
    };

    [Theory]
    [MemberData(nameof(Doubted))]
    public void An_unparseable_profile_value_or_a_suspect_role_date_downgrades_the_conflict_to_review(SourceProfile p)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), p, News("張文華（49歲）涉嫌詐欺。", On));
        Assert.Equal((StatedDobConflict, null, Review), (r.HardConflict, r.Stage3Row, r.Decision));
        Assert.Equal([StatedDobConflict, SourceQualityDowngrade], r.ReasonCodes);
    }

    [Fact]
    public void Medium_support_does_not_keep_a_far_age_from_concluding()
    {
        var s = Customer() with { Employments = [new Employment(Org, null, new PartialDate(2010), new PartialDate(2016))] };
        var p = Listed() with { Roles = [new ProfileRole("經理", Org, new PartialDate(2012, 1, 1), new PartialDate(2015))] };
        var r = IdentityDecisionPolicy.Decide(s, p, News("張文華（49歲）涉嫌詐欺。", On));
        Assert.Equal((Direction.Support, Strength.Medium), (r.Evidence[EvidenceGroup.Employment].Direction, r.Evidence[EvidenceGroup.Employment].Strength));
        Assert.Equal((StatedDobConflict, NoMatch), (r.HardConflict, r.Decision));
    }

    [Theory]
    [InlineData("張文華（男，民國70年1月1日生）涉嫌詐欺。張文華（民國50年3月3日生）否認。", null, NewsBirthDateDifference, null)]
    [InlineData("張文華（60歲）涉嫌詐欺。", "2026-03-01", AgeDifferenceAtReport, StatedDobConflict)]
    public void An_agreeing_document_outranks_what_the_news_states(string text, string? on, string alongside, string? hardWithout)
    {
        var news = News(text) with { PublishedOn = Date(on) };
        var without = IdentityDecisionPolicy.Decide(Customer(), Listed(), news);
        Assert.Equal((hardWithout, hardWithout is null ? Stage3Rows.Conflict : null), (without.HardConflict, without.Stage3Row));
        var r = IdentityDecisionPolicy.Decide(Customer() with { Identification = Passport }, Listed() with { Identifications = [Passport] }, news);
        Assert.Equal((Stage3Rows.UniqueIdentifier, ProbableMatch), (r.Stage3Row, r.Decision));
        Assert.Equal([UniqueIdentifierAgreement, alongside], r.ReasonCodes);
    }
}
