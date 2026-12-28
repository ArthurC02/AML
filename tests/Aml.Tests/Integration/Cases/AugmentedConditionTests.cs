using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PublicTextReading.Stages;
using static Aml.Tests.EditedCase;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(SourceConditions), typeof(DispositionPolicy))]
public class AugmentedConditionTests
{
    private const string Listed = "1\tNguyễn Thị Hồng Nhung\t100\tDJ PRIMARY\t90000031\t未符合\t符合\t確認後符合\t不是", Alias = "2\tNguyen Thi Hong Nhung\t100\tDJ ALT\t90000031\t未符合\t符合\t確認後符合\t不是";

    private static readonly string Profile21 = Profile("90000021"), News21 = News("90000021"), Profile31 = Profile("90000031");

    private static AlertResult Alert(EditedCase edited) => Assert.Single(EditedCaseAnalysis.Analyse(edited).Analysis.Alerts);

    private static AlertResult Categorised(string category) => Alert(new EditedCase("GC-03").Edit(Profile31, "1\tOther Official List\t", $"1\t{category}\t"));

    private static AlertResult Flagged(string flags) => Alert(new EditedCase("GC-03").Edit(Table, Listed, $"{Listed}\t{flags}"));

    [Fact]
    public void AUG_02_05_indictment_in_the_news_sets_legal_stage_indicted()
    {
        var condition = Assert.Single(Alert(new EditedCase("GC-02").Edit(News21, "檢方已分案偵辦", "檢方已依詐欺罪嫌起訴")).Conditions);
        Assert.Equal((ListType.AdverseMedia, LegalStage.Indicted, AmlRelevance.Uncertain), (condition.Type, condition.LegalStage, condition.AmlRelevance));
    }

    [Fact]
    public void AUG_02_06_money_laundering_keyword_adds_a_risk_category() =>
        Assert.Equal(["FRAUD", "TAX_EVASION", "MONEY_LAUNDERING"],
            Assert.Single(Alert(new EditedCase("GC-02").Edit(Profile21, "關鍵字:\tFraud; Tax Evasion", "關鍵字:\tFraud; Tax Evasion; Money Laundering")).Conditions).RiskCategories);

    [Fact]
    public void AUG_02_13_adverse_news_on_non_predicate_conduct_is_unrelated_and_set_aside()
    {
        var alert = Alert(new EditedCase("GC-02").Edit(Profile21, "1\tSpecial Interest Person (SIP)\tFraud", "1\tAdverse Media\t").Edit(Profile21, "關鍵字:\tFraud; Tax Evasion\n", "")
            .Edit(News21, "貿易商虛開發票逃漏稅", "貿易商負責人酒駕").Edit(News21, "負責人涉詐欺", "移送法辦")
            .Edit(News21, "一家貿易公司負責人林美玲涉嫌以虛設交易詐取貨款，並開立不實發票逃漏稅捐，檢方已分案偵辦", "林美玲酒後駕車肇事，警方依公共危險罪移送"));
        var condition = Assert.Single(alert.Conditions);
        Assert.Equal((ListType.AdverseMedia, AmlRelevance.Unrelated, IdentityDecision.Review), (condition.Type, condition.AmlRelevance, alert.Identity.Decision));
        Assert.Equal((Recommendation.NotOnList, DispositionPolicy.AdverseUnrelated), (alert.Disposition.Recommendation, alert.Disposition.ReasonCodes[0]));
    }

    [Theory]
    [InlineData("林美玲犯詐欺取財罪，處有期徒刑一年。\n王大明無罪。", LegalStage.Convicted)]
    [InlineData("王大明犯詐欺取財罪，處有期徒刑一年。\n林美玲無罪。", LegalStage.Acquitted)]
    public void AUG_02_22_a_judgments_order_gives_the_profile_persons_own_outcome(string order, LegalStage stage)
    {
        var judgment = $"被告 林美玲\n被告 王大明\n上列被告因詐欺案件，經檢察官提起公訴，本院判決如下：\n主 文\n{order}\n理 由\n被告二人被訴詐欺取財。";
        Assert.Equal(stage, Assert.Single(Alert(new EditedCase("GC-02").Edit(News21, "檢方已分案偵辦。", judgment)).Conditions).LegalStage);
    }

    [Fact]
    public void AUG_03_01_foreign_pep_is_presumed_on_list_article_22_1()
    {
        var alert = Categorised("Politically Exposed Person");
        Assert.Equal((ListType.Pep, IdentityDecision.ProbableMatch), (Assert.Single(alert.Conditions).Type, alert.Identity.Decision));
        Assert.Equal((Recommendation.OnList, DispositionPolicy.ForeignPepPresumption), (alert.Disposition.Recommendation, alert.Disposition.ReasonCodes[0]));
    }

    [Fact]
    public void AUG_03_06_rca_has_no_presumption_and_an_undecided_identity_stays_in_review()
    {
        var alert = Categorised("Relative or Close Associate (RCA)");
        var condition = Assert.Single(alert.Conditions);
        Assert.Equal((ListType.Rca, "RCA_UNCONFIRMED", ScreeningAssessment.Review, null), (condition.Type, condition.PepType, alert.PairResult, alert.Disposition.Recommendation));
    }

    [Fact]
    public void AUG_03_07_active_named_sanction_measure_is_a_high_priority_alert()
    {
        var alert = Alert(new EditedCase("GC-03").Edit(Profile31, "1\tOther Official List\t", "1\tSanctions Lists\t")
            .Edit(Profile31, "Example Provincial Police\tWanted Persons List", "Example Ministry of Finance\tExample Sanctions List"));
        var condition = Assert.Single(alert.Conditions);
        Assert.Equal((ListType.Sanction, ConditionStatus.Hit, "Example Sanctions List", "Example Ministry of Finance"), (condition.Type, condition.Status, condition.Program, condition.Jurisdiction));
        Assert.Equal((ScreeningAssessment.Review, ReviewPriority.High), (alert.PairResult, alert.ReviewPriority));
    }

    [Fact]
    public void AUG_03_09_inactive_wanted_list_is_not_described_as_wanted()
    {
        var condition = Assert.Single(Alert(new EditedCase("GC-03").Edit(Profile31, "Wanted Persons List\tActive", "Wanted Persons List\tRemoved")).Conditions);
        Assert.Equal((ListType.OtherOfficialList, LegalStage.Unknown), (condition.Type, condition.LegalStage));
    }

    [Fact]
    public void AUG_03_11_pep_flag_wins_over_the_category_and_records_the_conflict()
    {
        var alert = Flagged("是\t否\t否");
        var pep = alert.Conditions.Single(c => c.Type == ListType.Pep);
        Assert.Equal((ConditionStatus.Hit, ConditionBasis.Flag, Recommendation.OnList), (pep.Status, pep.Basis, alert.Disposition.Recommendation));
        Assert.Contains(SourceConditions.FlagCategoryConflict, pep.ReasonCodes);
        Assert.Contains(alert.Conditions, c => c.Status == ConditionStatus.NotHit);
    }

    [Fact]
    public void AUG_03_12_all_flags_no_is_not_applicable()
    {
        var alert = Alert(new EditedCase("GC-03").Edit(Table, Listed, Listed + "\t否\t否\t否").Edit(Table, Alias, Alias + "\t否\t否\t否"));
        Assert.All(alert.Conditions, c => Assert.Equal(ConditionStatus.NotHit, c.Status));
        Assert.Equal(ScreeningAssessment.NotApplicable, alert.PairResult);
    }

    [Fact]
    public void AUG_03_14_blacklist_flag_takes_its_type_from_the_official_list_entry()
    {
        var listed = Flagged("否\t是\t否").Conditions.Single(c => c.Status == ConditionStatus.Hit);
        Assert.Equal((ListType.OfficialWantedList, LegalStage.Wanted, ConditionBasis.Flag), (listed.Type, listed.LegalStage, listed.Basis));
    }

    [Fact]
    public void AUG_12_05_the_2026_10_14_ruling_is_flagged_without_a_recommendation()
    {
        var disposition = Alert(new EditedCase("GC-12")).Disposition;
        Assert.Null(disposition.Recommendation);
        Assert.Contains(DispositionPolicy.Ruling20261014MayApply, disposition.ReasonCodes);
    }
}
