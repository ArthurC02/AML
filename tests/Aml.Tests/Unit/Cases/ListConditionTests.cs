using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Tests.Unit.Cases.ScreenedPair;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(SourceConditions))]
public class ListConditionTests
{
    [Theory]
    [InlineData(FlagValue.Missing, FlagValue.Yes, false, "Sanctions Lists", null, "SDN List", "Sanction:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.Yes, false, "Special Interest Person (SIP)", "Fraud", "UN Sanctions List", "Sanction:Hit,AdverseMedia:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.Yes, false, "Politically Exposed Person", null, "UN Sanctions List", "Sanction:Hit,Pep:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.Yes, false, "Relative or Close Associate (RCA)", "Spouse", "EU Sanctions Regime", "Sanction:Hit,Rca:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.Yes, false, "Politically Exposed Person", null, null, "Unknown:Unknown,Pep:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.No, false, "Sanctions Lists", null, null, "Sanction:Unknown")]
    [InlineData(FlagValue.Missing, FlagValue.No, false, "Special Interest Person (SIP)", "Fraud", "UN Sanctions List", "Sanction:Unknown,AdverseMedia:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.No, false, "Politically Exposed Person", null, null, "Unknown:NotHit,Pep:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.Unparseable, false, "Sanctions Lists", null, "SDN List", "Sanction:Unknown")]
    [InlineData(FlagValue.Missing, FlagValue.Unparseable, false, "Relative or Close Associate (RCA)", "Spouse", null, "Unknown:Unknown,Rca:Hit")]
    [InlineData(FlagValue.Yes, FlagValue.Missing, false, "Politically Exposed Person", null, null, "Pep:Hit")]
    [InlineData(FlagValue.Yes, FlagValue.Missing, false, "Special Interest Person (SIP)", "Fraud", null, "Pep:Hit,AdverseMedia:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.Missing, true, "Relative or Close Associate (RCA)", "Spouse", null, "Rca:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.Missing, true, "Politically Exposed Person", null, null, "Pep:Hit,Rca:Hit")]
    [InlineData(FlagValue.No, FlagValue.Yes, true, "Sanctions Lists", null, "SDN List", "Pep:NotHit,Sanction:Hit,Rca:Hit")]
    [InlineData(FlagValue.No, FlagValue.Missing, false, "Sanctions Lists", null, "SDN List", "Pep:NotHit,Sanction:Hit")]
    [InlineData(FlagValue.No, FlagValue.No, false, "Relative or Close Associate (RCA)", "Spouse", null, "Pep:NotHit,Unknown:NotHit,Rca:Hit")]
    public void source_conditions_decision_table(FlagValue pep, FlagValue blacklist, bool isRca, string category, string? sub, string? list, string expected)
    {
        var entry = list is null ? null : new OfficialListEntry("UN", list, "Active", null);
        var conditions = SourceConditions.Determine(Profile(category, sub, entry), isRca, null, TestDates.AsOf, Flags(pep, blacklist));
        Assert.Equal(expected, string.Join(",", conditions.Select(c => $"{c.Type}:{c.Status}")));
    }

    [Fact]
    public void a_flag_with_a_value_still_wins_over_its_category()
    {
        var pep = Analyze(Profile("Politically Exposed Person"), Flags(pep: FlagValue.No)).Conditions.Single(c => c.Type == ListType.Pep);
        Assert.Equal(ConditionStatus.NotHit, pep.Status);
        Assert.Contains(SourceConditions.FlagCategoryConflict, pep.ReasonCodes);
    }

    [Theory]
    [InlineData("Cousin", true)]
    [InlineData("堂兄弟", true)]
    [InlineData("叔叔", true)]
    [InlineData("姑媽", true)]
    [InlineData("舅母", true)]
    [InlineData("表姨", true)]
    [InlineData("表哥", true)]
    [InlineData("小叔, 表舅", true)]
    [InlineData("大舅媽", true)]
    [InlineData("大姑丈", true)]
    [InlineData("小叔", false)]
    [InlineData("大舅子", false)]
    [InlineData("小姨子", false)]
    public void a_relation_outside_the_statutory_family_is_flagged_and_still_hit(string sub, bool outside)
    {
        var rca = Assert.Single(Analyze(Profile("Relative or Close Associate (RCA)", sub)).Conditions);
        Assert.Equal(ConditionStatus.Hit, rca.Status);
        Assert.NotEqual("PEP_FAMILY", rca.PepType);
        Assert.Equal(outside, rca.ReasonCodes.Contains(SourceConditions.RcaOutsideStatutoryScope));
    }

    [Theory]
    [InlineData("Politically Exposed Person", "Family Member", "PEP_FAMILY")]
    [InlineData("Politically Exposed Person", "Close Associate", "PEP_CLOSE_ASSOCIATE")]
    [InlineData("Politically Exposed Person", "Former PEP", "FORMER_PEP")]
    [InlineData("Politically Exposed Person", null, null)]
    [InlineData("Relative or Close Associate (RCA)", "Spouse", "PEP_FAMILY")]
    [InlineData("Relative or Close Associate (RCA)", null, "RCA_UNCONFIRMED")]
    public void Pep_subtype_comes_from_the_subcategory(string category, string? sub, string? expected) =>
        Assert.Equal(expected, Assert.Single(SourceConditions.Determine(Profile(category, sub), false, null, TestDates.AsOf)).PepType);

    [Fact]
    public void An_active_wanted_list_entry_does_not_confirm_a_sanction_measure()
    {
        var wanted = SourceConditions.Determine(Profile("Sanctions Lists", list: new OfficialListEntry("MJIB", "Wanted List", "Active", null)), false, null, TestDates.AsOf)
            .Single(c => c.Type == ListType.Sanction);
        Assert.Equal(ConditionStatus.Unknown, wanted.Status);
        Assert.Contains(SourceConditions.SanctionMeasureNotConfirmed, wanted.ReasonCodes);
    }

    [Fact]
    public void Sanction_without_an_active_named_measure_is_unknown_not_hit()
    {
        var c = Assert.Single(Analyze(Profile("Sanctions Lists")).Conditions);
        Assert.Equal(ListType.Sanction, c.Type);
        Assert.Equal(ConditionStatus.Unknown, c.Status);
        Assert.Contains(SourceConditions.SanctionMeasureNotConfirmed, c.ReasonCodes);

        var active = Assert.Single(Analyze(Profile("Sanctions Lists", list: new OfficialListEntry("OFAC", "SDN List", "Active", null))).Conditions);
        Assert.Equal(ConditionStatus.Hit, active.Status);
        Assert.Equal("SDN List", active.Program);
        Assert.Equal("OFAC", active.Jurisdiction);
    }

    [Theory]
    [InlineData(false, "判定為 PEP（條件狀態 NOT_HIT，RCA 超出法定範圍（RCA_OUTSIDE_STATUTORY_SCOPE）、旗標與類別矛盾（FLAG_CATEGORY_CONFLICT））、RCA（RCA 超出法定範圍（RCA_OUTSIDE_STATUTORY_SCOPE）；旗標與類別矛盾（FLAG_CATEGORY_CONFLICT））；")]
    [InlineData(true, "判定為 PEP、RCA（RCA 旗標（IS_RCA_FLAG））；")]
    public void the_summary_names_every_reason_code_of_every_condition(bool isRca, string expected)
    {
        var p = isRca ? Profile("Politically Exposed Person")
            : Profile("Politically Exposed Person") with { Categories = [new("Politically Exposed Person", null), new("Relative or Close Associate (RCA)", "Cousin")] };
        var input = Listed(p, new CandidateRow("張文華", new("1"), null, isRca, Flags(pep: isRca ? FlagValue.Yes : FlagValue.No)));
        Assert.Contains(expected, ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Alerts[0].Summary.ExternalData, StringComparison.Ordinal);
    }

    [Fact]
    public void the_summary_names_a_reason_code_that_is_the_stage_basis_once()
    {
        var input = Listed(Profile("Adverse Media"), new CandidateRow("張文華", new("1"), null, false, null));
        var a = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        var confirmed = Condition(ListType.AdverseMedia) with
        {
            LegalStage = LegalStage.Convicted,
            LegalStageBasis = StageBasis.SecondLookConfirmed,
            ReasonCodes = [StageVote.ReadersDisagree, StageBasis.SecondLookConfirmed],
        };
        var text = ExplanationBuilder.Build(input, a with { Alerts = [a.Alerts[0] with { Conditions = [confirmed] }] }).Alerts[0].Summary.ExternalData;
        Assert.Contains("判定為 ADVERSE_MEDIA（法律階段 CONVICTED（依據：第二次判讀確認（STAGE_SECOND_LOOK_CONFIRMED））；法律階段讀取者不一致（STAGE_READERS_DISAGREE））；",
            text, StringComparison.Ordinal);
    }

    private static CaseInput Listed(SourceProfile profile, CandidateRow row) =>
        new(Subject(), [row], new Dictionary<ProfileId, SourceProfile> { [new("1")] = profile }, new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
}
