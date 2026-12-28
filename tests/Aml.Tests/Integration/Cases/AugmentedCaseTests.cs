using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.SharedKernel.ComparisonStatus;
using static Aml.Tests.EditedCase;
using static Aml.Tests.Integration.Cases.EditedCaseAnalysis;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseAnalyzer))]
public class AugmentedCaseTests
{
    private static readonly string Profile11 = Profile("90000011"), Profile21 = Profile("90000021"), News21 = News("90000021");

    private static Alert Alert(EditedCase edited) => Assert.Single(Analyse(edited).Analysis.Alerts);

    private static (Direction, ComparisonStatus, Strength, string?) Of(IdentityResult id, EvidenceGroup group) => id.Evidence[group] is var e ? (e.Direction, e.Status, e.Strength, e.Detail) : default;

    private static EditedCase WithNationalId(string number) => new EditedCase("GC-11").Add(Profile11, $"身分證明:\n編號\t類型\t號碼\t國家\n1\tNational ID\t{number}\tTaiwan");

    [Fact]
    public void AUG_11_01_same_national_id_and_name_give_match_and_hit()
    {
        var (_, a) = Analyse(WithNationalId("A123456789"));
        var id = Assert.Single(a.Alerts).Identity;
        Assert.Equal((Exact, Strength.Unique), (id.Evidence[EvidenceGroup.IdentityDocument].Status, id.Evidence[EvidenceGroup.IdentityDocument].Strength));
        Assert.Equal(((int?)null, IdentityDecision.Match), (id.Stage3Row, id.Decision));
        Assert.Equal(["DIRECT_DOCUMENT_MATCH", ReasonCodes.UniqueIdentifierAgreement], id.ReasonCodes);
        Assert.Equal(ScreeningAssessment.Hit, a.CaseResult());
    }

    [Fact]
    public void AUG_11_02_national_ids_three_positions_apart_conclude_no_match()
    {
        var alert = Alert(WithNationalId("A124556788"));
        Assert.Equal((ReasonCodes.NationalIdConflict, IdentityDecision.NoMatch, ScreeningAssessment.NoHit), (alert.Identity.HardConflict, alert.Identity.Decision, alert.PairResult));
        Assert.Equal([ReasonCodes.NationalIdConflict], alert.Identity.ReasonCodes);
        Assert.Equal(ReasonCodes.NationalIdConflict, alert.Identity.Evidence[EvidenceGroup.IdentityDocument].Detail);
    }

    [Fact]
    public void AUG_11_06_death_before_the_profiles_own_birth_is_downgraded_to_review()
    {
        var (input, a) = Analyse(new EditedCase("GC-11").Edit(Profile11, "已故?:\tFalse", "已故?:\tTrue")
            .Edit(Profile11, "2\tDate of Birth\t1972", "2\tDate of Birth\t1972\n3\tDate of Death\t1970"));
        var id = Assert.Single(a.Alerts).Identity;
        Assert.Equal((ReasonCodes.DeathBeforeCustomerBirth, IdentityDecision.Review), (id.HardConflict, id.Decision));
        Assert.Equal([ReasonCodes.DeathBeforeCustomerBirth, ReasonCodes.SourceQualityDowngrade], id.ReasonCodes);
        Assert.Equal(CaseStatus.InReview, CaseRevisions.After(a).Status);
        Assert.Equal(new PartialDate(1970), input.Profiles[new("90000011")].DateOfDeath);
    }

    [Fact]
    public void AUG_11_07_profile_address_equal_to_the_old_style_customer_address_is_not_support()
    {
        var id = Alert(new EditedCase("GC-11").Add(Profile11, "地址:\n編號\t地址\t城市\t國家\n1\t新北市新莊區中華路35巷8號3樓\t新北市\tTaiwan")).Identity;
        Assert.Equal((Uncertain, "SAME_ADDRESS_NO_PERIOD", 4), (id.Evidence[EvidenceGroup.Address].Status, id.Evidence[EvidenceGroup.Address].Detail, id.Stage3Row));
    }

    [Fact]
    public void AUG_11_08_same_employer_in_a_common_period_with_full_dob_is_row_3()
    {
        var edited = new EditedCase("GC-11").Edit(Profile11, "Date of Birth\t1973", "Date of Birth\t1973/6/12")
            .Add(Profile11, "職位:\n編號\t職位\t組織\t起始日期\t結束日期\n1\t董事長\t宏遠投資股份有限公司\t2015/1\t2020/12");
        var (_, a) = Analyse(edited, s => s with { Employments = [new Employment("宏遠投資股份有限公司", "董事長", new PartialDate(2016), new PartialDate(2019))] });
        var id = Assert.Single(a.Alerts).Identity;
        Assert.Equal((Strength.Medium, 3, IdentityDecision.ProbableMatch, ReasonCodes.StrongSupportCombination),
            (id.Evidence[EvidenceGroup.Employment].Strength, id.Stage3Row, id.Decision, id.ReasonCodes[0]));
    }

    [Theory]
    [InlineData("張文華", ReasonCodes.EntitySeniorManagerAgreement)]
    [InlineData("林美玲", ReasonCodes.EntityNameAgreement)]
    public void AUG_11_12_a_legal_person_is_compared_on_its_senior_managers_then_its_name(string listedManager, string code)
    {
        var (input, a) = Analyse(new EditedCase("GC-11").Edit(Customer, "客戶類型\n個人", "客戶類型\n法人").Edit(Profile11, "記錄類型:\tPerson", "記錄類型:\tEntity")
            .Add(Profile11, $"關係人:\n編號\tProfile_ID\t姓名\t類型\t關係\n1\t90000099\t{listedManager}\tPerson\tDirector")
            .With(Related, "姓名/名稱 ：\n張文華\n類型 ：\n個人\n姓名/名稱 ：\n類型 ：\n法人\n姓名/名稱 ：\n宏遠投資股份有限公司\n類型 ：\n法人\n"));

        Assert.True(input.Subject.IsEntity);
        Assert.Equal([new Relative("張文華", "關聯人"), new Relative("宏遠投資股份有限公司", "關聯人", IsEntity: true)], input.Subject.Relatives!);
        var alert = Assert.Single(a.Alerts);
        Assert.Equal((IdentityDecision.Review, 5, ReviewPriority.Normal, ScreeningAssessment.Review), (alert.Identity.Decision, alert.Identity.Stage3Row, alert.ReviewPriority, alert.PairResult));
        Assert.Equal([code], alert.Identity.ReasonCodes);
    }

    [Fact]
    public void AUG_12_04_same_reference_number_on_the_profile_is_low_support_row_5()
    {
        var id = Alert(new EditedCase("GC-12").Add(Profile("90000012"), "其他識別碼:\n編號\t類型\t號碼\n1\tReference\tB123456780")).Identity;
        Assert.Equal((Exact, Strength.Low), (id.Evidence[EvidenceGroup.OtherIdentifier].Status, id.Evidence[EvidenceGroup.OtherIdentifier].Strength));
        Assert.Equal((SubjectMissing, 5, IdentityDecision.Review), (id.Evidence[EvidenceGroup.IdentityDocument].Status, id.Stage3Row, id.Decision));
    }

    private static (IdentityResult Chairman, IdentityResult Manager, CaseStatus Status) Directors(string born)
    {
        var (_, a) = Analyse(new EditedCase("GC-01").Edit(Customer, "1985/3/18", born));
        return (a.Alerts[0].Identity, a.Alerts[1].Identity, CaseRevisions.After(a).Status);
    }

    [Fact]
    public void AUG_01_01_minor_director_is_an_impossible_role_but_not_an_impossible_age()
    {
        var (chairman, manager, status) = Directors("1972/3/18");
        Assert.Equal((ReasonCodes.ImpossibleRoleAtReportedEvent, IdentityDecision.Review), (chairman.HardConflict, chairman.Decision));
        Assert.Equal((null, CaseStatus.InReview), (manager.HardConflict, status));
    }

    [Fact]
    public void AUG_01_02_minimum_role_age_boundary_splits_the_two_profiles()
    {
        var (chairman, manager, status) = Directors("1977/3/18");
        Assert.Equal((ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.NoMatch), (chairman.HardConflict, chairman.Decision));
        Assert.Equal((null, 6, IdentityDecision.Review, CaseStatus.InReview), (manager.HardConflict, manager.Stage3Row, manager.Decision, status));
    }

    [Fact]
    public void AUG_01_04_year_only_role_date_downgrades_the_validated_conflict_to_review()
    {
        var (input, a) = Analyse(new EditedCase("GC-01").Edit(Profile("90000001"), "1\t董事長\t宏遠投資股份有限公司\t1990/7\t1995/12", "1\t董事長\t宏遠投資股份有限公司\t1990\t1995/12"));
        var (chairman, manager) = (a.Alerts[0].Identity, a.Alerts[1].Identity);
        Assert.Equal((ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.Review, IdentityDecision.NoMatch), (chairman.HardConflict, chairman.Decision, manager.Decision));
        Assert.Equal([ReasonCodes.ImpossibleAgeAtReportedEvent, ReasonCodes.SourceQualityDowngrade], chairman.ReasonCodes);
        var gaps = ExplanationBuilder.Build(input, a).Alerts[0].Summary.KeyEvidenceOrGaps;
        Assert.StartsWith("硬衝突 IMPOSSIBLE_AGE_AT_REPORTED_EVENT，但來源品質有疑慮", gaps, StringComparison.Ordinal);
        Assert.DoesNotContain("足以排除", gaps, StringComparison.Ordinal);
    }

    [Fact]
    public void AUG_02_02_year_only_dob_conflict_is_dob_conflict_not_full_dob_conflict()
    {
        var id = Alert(new EditedCase("GC-02").Add(Profile21, "日期:\n編號\t類型\t日期\n1\tDate of Birth\t1980")).Identity;
        Assert.Equal(((int?)null, IdentityDecision.NoMatch, ReasonCodes.DobConflict), (id.Stage3Row, id.Decision, id.HardConflict));
        Assert.Equal([ReasonCodes.DobConflict], id.ReasonCodes);
    }

    [Fact]
    public void AUG_02_12_unparseable_customer_dob_is_disclosed()
    {
        var (input, a) = Analyse(new EditedCase("GC-02").Edit(Customer, "1975/9/2", "1975/9/2 (est.)"));
        Assert.Contains("UNPARSEABLE:出生日期", input.Subject.Findings.Written());
        Assert.Equal(SubjectMissing, Assert.Single(a.Alerts).Identity.Evidence[EvidenceGroup.DateOfBirth].Status);
    }

    private static EditedCase Stated(string bracket) => new EditedCase("GC-02").Edit(News21, "負責人林美玲涉嫌", $"負責人林美玲（{bracket}）涉嫌");

    [Theory]
    [InlineData("30歲", EvidenceGroup.StatedAge, ReasonCodes.AgeDifferenceAtReport)]
    [InlineData("女，民國70年1月1日生", EvidenceGroup.StatedBirthDate, ReasonCodes.NewsBirthDateDifference)]
    public void AUG_02_04_and_16_a_stated_age_or_birth_date_far_from_the_customer_concludes_no_match(string stated, EvidenceGroup group, string detail)
    {
        var (input, a) = Analyse(Stated(stated));
        var alert = Assert.Single(a.Alerts);
        Assert.Equal((Direction.Conflict, Conflict, detail), (alert.Identity.Evidence[group].Direction, alert.Identity.Evidence[group].Status, alert.Identity.Evidence[group].Detail));
        Assert.Equal((ReasonCodes.StatedDobConflict, (int?)null, IdentityDecision.NoMatch, ScreeningAssessment.NoHit), (alert.Identity.HardConflict, alert.Identity.Stage3Row, alert.Identity.Decision, alert.PairResult));
        Assert.Equal([ReasonCodes.StatedDobConflict], alert.Identity.ReasonCodes);
        var summary = Assert.Single(ExplanationBuilder.Build(input, a).Alerts).Summary.AgreementsAndDifferences;
        Assert.Equal(group == EvidenceGroup.StatedBirthDate, summary.Contains("不一致：新聞所載出生日期；", StringComparison.Ordinal));
    }

    private static void AssertSupportedByBirthDate(IdentityResult id)
    {
        Assert.Equal((Direction.Support, Exact, Strength.Medium, ReasonCodes.NewsBirthDateAgrees), Of(id, EvidenceGroup.StatedBirthDate));
        Assert.Equal((Direction.Neutral, ReasonCodes.NewsGenderAgrees), (id.Evidence[EvidenceGroup.StatedGender].Direction, id.Evidence[EvidenceGroup.StatedGender].Detail));
        Assert.Equal((5, IdentityDecision.Review, ReasonCodes.PartialSupportOnly), (id.Stage3Row, id.Decision, id.ReasonCodes[0]));
        Assert.Contains(ReasonCodes.NoBilateralDirectIdentifier, id.ReasonCodes);
    }

    [Fact]
    public void AUG_02_15_a_birth_date_in_the_news_that_agrees_is_medium_support_row_5() => AssertSupportedByBirthDate(Alert(Stated("女，民國64年9月2日生")).Identity);

    [Fact]
    public void AUG_02_21_a_judgments_party_lines_give_the_same_reading()
    {
        var id = Alert(new EditedCase("GC-02").Edit(News21, "負責人林美玲涉嫌", "被告 林美玲 女 民國64年9月2日生\n身分證統一編號：A223456788號\n住臺北市○○區○○路1號\n負責人林美玲涉嫌")).Identity;
        AssertSupportedByBirthDate(id);
        Assert.Equal(SubjectMissing, id.Evidence[EvidenceGroup.IdentityDocument].Status);
    }

    [Fact]
    public void AUG_02_18_a_news_date_against_an_agreeing_profile_date_is_shown_not_a_conflict()
    {
        var (input, a) = Analyse(Stated("女，民國70年1月1日生").Add(Profile21, "日期:\n編號\t類型\t日期\n1\tDate of Birth\t1975/9/2"));
        var alert = Assert.Single(a.Alerts);
        Assert.Equal((Direction.Neutral, Uncertain, Strength.None, ReasonCodes.NewsBirthDateDifference), Of(alert.Identity, EvidenceGroup.StatedBirthDate));
        Assert.Equal((4, IdentityDecision.ProbableMatch, ReviewPriority.Normal), (alert.Identity.Stage3Row, alert.Identity.Decision, alert.ReviewPriority));
        Assert.Contains(AssessmentPolicy.AttachedNewsDisagreesWithProfile, alert.PairReasonCodes);
        var summary = Assert.Single(ExplanationBuilder.Build(input, a).Alerts).Summary;
        Assert.EndsWith("來源不一致：新聞所載出生日期與名單記錄不同，附加新聞可能不是這位名單人物的。", summary.AgreementsAndDifferences);
        Assert.Contains("ATTACHED_NEWS_DISAGREES_WITH_PROFILE", summary.Conclusion);
    }
}
