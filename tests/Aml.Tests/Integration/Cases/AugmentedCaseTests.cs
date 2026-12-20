using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.Cases.Txt;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// Augmented cases (docs/plan/poc-delivery-plan.md#augmented-cases): one controlled change to a Golden Case, aimed at a rule
/// no Golden Case covers yet. The base folder is copied, never modified. Augmented cases are not Golden Cases: they are
/// not authoritative, carry no human label and stay out of the metrics. A real case replaces one when it arrives.
/// </summary>
[Integration(typeof(CaseAnalyzer))]
public class AugmentedCaseTests
{
    private const string Profile11 = "名單資料_90000011.txt";
    private const string Profile12 = "名單資料_90000012.txt";

    /// <summary>Copies the base case, applies each edit (the text must occur exactly once) and analyzes the result.</summary>
    private static (CaseInput Input, CaseAnalysis Analysis) Augment(string gc, (string File, string Find, string Replace)[] edits,
        Func<ScreenedSubject, ScreenedSubject>? subject = null, IReadOnlyDictionary<string, string>? addFiles = null, string[]? removeFiles = null)
    {
        var dir = Directory.CreateTempSubdirectory("aml-aug-");
        try
        {
            foreach (var f in Directory.GetFiles(GoldenCaseFiles.Folder(gc)))
                File.Copy(f, Path.Combine(dir.FullName, Path.GetFileName(f)));
            foreach (var name in removeFiles ?? []) File.Delete(Path.Combine(dir.FullName, name));
            foreach (var (name, content) in addFiles ?? new Dictionary<string, string>())
                File.WriteAllText(Path.Combine(dir.FullName, name), content);
            foreach (var (file, find, replace) in edits)
            {
                var path = Path.Combine(dir.FullName, file);
                var text = File.ReadAllText(path).ReplaceLineEndings("\n"); // Windows checkouts may have CRLF
                Assert.True(text.Split(find).Length == 2, $"{gc}/{file}: '{find}' must occur exactly once");
                File.WriteAllText(path, text.Replace(find, replace, StringComparison.Ordinal));
            }
            var input = TxtCaseReader.Read(dir.FullName);
            if (subject is not null) input = input with { Subject = subject(input.Subject) };
            var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);
            CodeCatalogFileTests.AssertKnown(input, analysis);
            return (input, analysis);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static (string, string, string) Before(string file, string anchor, string inserted) => (file, anchor, inserted + "\n" + anchor);

    private static IdentityResult Identity(CaseAnalysis a, string profile = "DJ:90000011") =>
        a.Hits.Single(h => h.Profile.ProfileKey.ToString() == profile).Identity;

    // GC-11: customer born 1973/6/12, TW national ID A123456789; Profile has year-only DOBs 1973 and 1972, no document.

    [Fact]
    public void AUG_11_01_same_national_id_and_name_give_match_and_hit()
    {
        var (_, a) = Augment("GC-11", [Before(Profile11, "狀態:\tActive", "身分證明:\n編號\t類型\t號碼\t國家\n1\tNational ID\tA123456789\tTaiwan")]);
        var id = Identity(a);
        Assert.Equal((Exact, Strength.Unique), (id.Evidence[EvidenceGroup.Document].Status, id.Evidence[EvidenceGroup.Document].Strength));
        Assert.Equal(((int?)null, IdentityDecision.Match), (id.Stage3Row, id.Decision));
        Assert.Equal(["DIRECT_DOCUMENT_MATCH", ReasonCodes.UniqueIdentifierAgreement], id.ReasonCodes);
        Assert.Equal(ScreeningAssessment.Hit, CaseLifecycle.Aggregate(a));
    }

    [Fact]
    public void AUG_11_02_national_ids_three_positions_apart_conclude_no_match()
    {
        var (_, a) = Augment("GC-11", [Before(Profile11, "狀態:\tActive", "身分證明:\n編號\t類型\t號碼\t國家\n1\tNational ID\tA124556788\tTaiwan")]);
        var hit = a.Hits.Single(h => h.Profile.ProfileKey.ToString() == "DJ:90000011");
        Assert.Equal((ReasonCodes.NationalIdConflict, IdentityDecision.NoMatch, ScreeningAssessment.NoHit), (hit.Identity.HardConflict, hit.Identity.Decision, hit.PairResult));
        Assert.Equal([ReasonCodes.NationalIdConflict], hit.Identity.ReasonCodes);
        Assert.Equal(ReasonCodes.NationalIdConflict, hit.Identity.Evidence[EvidenceGroup.Document].Detail);
    }

    [Fact]
    public void AUG_11_03_passport_is_not_comparable_and_does_not_block_row_4()
    {
        var (_, a) = Augment("GC-11", [Before(Profile11, "狀態:\tActive", "身分證明:\n編號\t類型\t號碼\t國家\n1\tPassport\t312345678\tTaiwan")]);
        var id = Identity(a);
        Assert.Equal((Uncertain, "NOT_COMPARABLE"), (id.Evidence[EvidenceGroup.Document].Status, id.Evidence[EvidenceGroup.Document].Detail));
        // A document of another type is not comparable, which is not unsettled: GC-11 stays at row 4.
        Assert.Equal((4, IdentityDecision.ProbableMatch), (id.Stage3Row, id.Decision));
    }

    [Fact]
    public void AUG_11_04_full_dob_agreement_is_a_bilateral_direct_identifier()
    {
        var (_, a) = Augment("GC-11", [(Profile11, "Date of Birth\t1973", "Date of Birth\t1973/6/12")]);
        var id = Identity(a);
        Assert.Equal((Exact, Strength.High), (id.Evidence[EvidenceGroup.DateOfBirth].Status, id.Evidence[EvidenceGroup.DateOfBirth].Strength));
        Assert.Equal((4, IdentityDecision.ProbableMatch), (id.Stage3Row, id.Decision));
        Assert.DoesNotContain(ReasonCodes.NoBilateralDirectIdentifier, id.ReasonCodes);
    }

    [Fact]
    public void AUG_11_05_a_different_full_dob_within_two_years_is_agreement_within_tolerance()
    {
        // The dates are under two years apart: within the tolerance (user, 2026-11-27), not FULL_DOB_CONFLICT.
        var (_, a) = Augment("GC-11", [(Profile11, "Date of Birth\t1973", "Date of Birth\t1973/8/1")]);
        var id = Identity(a);
        Assert.Equal((4, IdentityDecision.ProbableMatch), (id.Stage3Row, id.Decision));
        Assert.Equal((Direction.Support, Strength.Low, ReasonCodes.DobAgreesWithinTolerance),
            (id.Evidence[EvidenceGroup.DateOfBirth].Direction, id.Evidence[EvidenceGroup.DateOfBirth].Strength, id.Evidence[EvidenceGroup.DateOfBirth].Detail));
    }

    [Fact]
    public void AUG_11_06_death_before_the_profiles_own_birth_is_downgraded_to_review()
    {
        // The Profile dies (1970) before its own birth years (1972, 1973): the date of death is suspect, so the validated rule is held at REVIEW.
        var (input, a) = Augment("GC-11",
        [
            (Profile11, "已故?:\tFalse", "已故?:\tTrue"),
            (Profile11, "2\tDate of Birth\t1972", "2\tDate of Birth\t1972\n3\tDate of Death\t1970"),
        ]);
        var hit = a.Hits.Single(h => h.Profile.ProfileKey.ToString() == "DJ:90000011");
        Assert.Equal((ReasonCodes.DeathBeforeCustomerBirth, IdentityDecision.Review), (hit.Identity.HardConflict, hit.Identity.Decision));
        Assert.Equal([ReasonCodes.DeathBeforeCustomerBirth, ReasonCodes.SourceQualityDowngrade], hit.Identity.ReasonCodes);
        Assert.Equal(CaseStatus.InReview, CaseLifecycle.AfterAnalysis(a, CaseStatus.Open));
        Assert.Equal(new PartialDate(1970), input.Profiles[new("90000011")].DateOfDeath);
    }

    [Fact]
    public void AUG_11_07_profile_address_equal_to_the_old_style_customer_address_is_not_support()
    {
        var (_, a) = Augment("GC-11", [Before(Profile11, "狀態:\tActive", "地址:\n編號\t地址\t城市\t國家\n1\t新北市新莊區中華路35巷8號3樓\t新北市\tTaiwan")]);
        var id = Identity(a);
        Assert.Equal((Uncertain, "SAME_ADDRESS_NO_PERIOD"), (id.Evidence[EvidenceGroup.Address].Status, id.Evidence[EvidenceGroup.Address].Detail));
        Assert.Equal(4, id.Stage3Row); // unchanged from GC-11
    }

    [Fact]
    public void AUG_11_08_same_employer_in_a_common_period_with_full_dob_is_row_3()
    {
        var (_, a) = Augment("GC-11",
            [
                (Profile11, "Date of Birth\t1973", "Date of Birth\t1973/6/12"),
                Before(Profile11, "狀態:\tActive", "職位:\n編號\t職位\t組織\t起始日期\t結束日期\n1\t董事長\t宏遠投資股份有限公司\t2015/1\t2020/12"),
            ],
            s => s with { Employments = [new Employment("宏遠投資股份有限公司", "董事長", new PartialDate(2016), new PartialDate(2019))] });
        var id = Identity(a);
        Assert.Equal(Strength.Medium, id.Evidence[EvidenceGroup.Employment].Strength);
        Assert.Equal((3, IdentityDecision.ProbableMatch), (id.Stage3Row, id.Decision));
        Assert.Equal(ReasonCodes.StrongSupportCombination, id.ReasonCodes[0]);
    }

    [Fact]
    public void AUG_11_09_unread_attachments_are_disclosed()
    {
        var (input, _) = Augment("GC-11", [], addFiles: new Dictionary<string, string>
        {
            ["截圖.png"] = "not really an image",
            ["附件.txt"] = "<html><body>page source</body></html>",
        });
        Assert.Contains("UNSUPPORTED_ATTACHMENT:截圖.png", input.Subject.Findings);
        Assert.Contains("UNSUPPORTED_ATTACHMENT:附件.txt", input.Subject.Findings);
    }

    private const string Case11LastRow = "2\t钟仁声\t100\tDJ ALT\t90000011\t未符合\t符合\t確認後符合\t不是";

    [Fact]
    public void AUG_11_10_processing_record_is_imported_decision_only()
    {
        var (input, a) = Augment("GC-11",
            [("案件資訊.txt", Case11LastRow, Case11LastRow + "\n\n客戶檢核處理紀錄\n日期\t人員\t結果\n2026/9/12\t專員甲\t確認後符合")]);
        Assert.Contains(input.ImportedDecisions, d => d.Field == "客戶檢核處理紀錄" && d.Value.Contains("確認後符合", StringComparison.Ordinal));
        Assert.Equal(2, Assert.Single(a.Hits).CandidateRows); // the record table never becomes a candidate row
        Assert.DoesNotContain("LEGACY_RECORD_BOUNDARY_UNCLEAR", input.Subject.Findings);
    }

    [Fact]
    public void AUG_11_11_text_after_the_processing_record_makes_the_boundary_unclear()
    {
        var (input, _) = Augment("GC-11",
            [("案件資訊.txt", Case11LastRow, Case11LastRow + "\n\n客戶檢核處理紀錄\n日期\t人員\t結果\n2026/9/12\t專員甲\t確認後符合\n經查與名單人物為同一人")]);
        Assert.Contains("LEGACY_RECORD_BOUNDARY_UNCLEAR", input.Subject.Findings);
    }

    // GC-12: related party 陳志明, no gender; Profile has an Employer entity and a Wife, no DOB.

    [Fact]
    public void AUG_12_04_same_reference_number_on_the_profile_is_low_support_row_5()
    {
        var (_, a) = Augment("GC-12", [Before(Profile12, "狀態:\tActive", "其他識別碼:\n編號\t類型\t號碼\n1\tReference\tB123456780")]);
        var id = Identity(a, "DJ:90000012");
        Assert.Equal((Exact, Strength.Low), (id.Evidence[EvidenceGroup.OtherIdentifier].Status, id.Evidence[EvidenceGroup.OtherIdentifier].Strength));
        Assert.Equal(ComparisonStatus.SubjectMissing, id.Evidence[EvidenceGroup.Document].Status); // never DOCUMENT evidence
        Assert.Equal((5, IdentityDecision.Review), (id.Stage3Row, id.Decision));
    }

    [Fact]
    public void AUG_12_01_spouse_named_on_both_sides_is_support_row_5()
    {
        var (_, a) = Augment("GC-12", [], s => s with { Relatives = [new Relative("HSU YA TING", "配偶")] });
        var id = Identity(a, "DJ:90000012");
        Assert.Equal((Exact, Strength.Medium), (id.Evidence[EvidenceGroup.Relationship].Status, id.Evidence[EvidenceGroup.Relationship].Strength));
        Assert.Equal((5, IdentityDecision.Review), (id.Stage3Row, id.Decision));
    }

    [Fact]
    public void AUG_12_02_undated_employer_match_stays_uncertain()
    {
        var (_, a) = Augment("GC-12", [], s => s with { Employments = [new Employment("Heng Yuan Life Industry Company Limited", null, null, null)] });
        var id = Identity(a, "DJ:90000012");
        Assert.Equal("SAME_ORGANIZATION_NO_COMMON_PERIOD", id.Evidence[EvidenceGroup.Employment].Detail);
        Assert.Equal(6, id.Stage3Row);
    }

    // A made-up legal person: GC-11's customer turned into a company whose Case carries the related-party file, against
    // an organization record. No registration number is comparable, so the manager both sides name is what there is; with
    // another manager the record's name, the same as the customer's, agrees by the organisation name comparison
    // (identity-adjudication.md#organisation-name-comparison): REVIEW on row 5, never a conclusion.
    [Theory]
    [InlineData("張文華", ReasonCodes.EntitySeniorManagerAgreement, 5, ReviewPriority.Normal)]
    [InlineData("林美玲", ReasonCodes.EntityNameAgreement, 5, ReviewPriority.Normal)]
    public void AUG_11_12_a_legal_person_is_compared_on_its_senior_managers_then_its_name(string listedManager, string code, int? row, ReviewPriority priority)
    {
        var (input, a) = Augment("GC-11",
            [
                ("客戶-背景資料.txt", "客戶類型\n個人", "客戶類型\n法人"),
                (Profile11, "記錄類型:\tPerson", "記錄類型:\tEntity"),
                Before(Profile11, "狀態:\tActive", $"關係人:\n編號\tProfile_ID\t姓名\t類型\t關係\n1\t90000099\t{listedManager}\tPerson\tDirector"),
            ],
            addFiles: new Dictionary<string, string> { ["客戶-關聯人背景資料.txt"] = "姓名/名稱 ：\n張文華\n類型 ：\n個人\n姓名/名稱 ：\n類型 ：\n法人\n姓名/名稱 ：\n宏遠投資股份有限公司\n類型 ：\n法人\n" });

        // The nameless block in the middle is no one, and its 類型 does not turn the person before it into a company.
        Assert.True(input.Subject.IsEntity);
        Assert.Equal([new Relative("張文華", "關聯人"), new Relative("宏遠投資股份有限公司", "關聯人", IsEntity: true)], input.Subject.Relatives!);
        var hit = Assert.Single(a.Hits);
        Assert.Equal((IdentityDecision.Review, row, priority), (hit.Identity.Decision, hit.Identity.Stage3Row, hit.ReviewPriority));
        Assert.Equal([code], hit.Identity.ReasonCodes);
        Assert.Equal(ScreeningAssessment.Review, hit.PairResult);
    }

    [Fact]
    public void AUG_12_03_entity_record_is_non_person_review()
    {
        var (_, a) = Augment("GC-12", [(Profile12, "記錄類型:\tPerson", "記錄類型:\tEntity")]);
        var id = Identity(a, "DJ:90000012");
        Assert.Equal([ReasonCodes.NonPersonSubjectReview], id.ReasonCodes);
        Assert.Equal(IdentityDecision.Review, id.Decision);
    }

    // GC-01: customer born 1985/3/18; Profile 1 chairman (董事長) from 1990/7, Profile 2 general manager from 1991/3.

    [Fact]
    public void AUG_01_01_minor_director_is_an_impossible_role_but_not_an_impossible_age()
    {
        var (_, a) = Augment("GC-01", [("客戶-背景資料.txt", "1985/3/18", "1972/3/18")]);
        var chairman = Identity(a, "DJ:90000001");
        Assert.Equal((ReasonCodes.ImpossibleRoleAtReportedEvent, IdentityDecision.Review), (chairman.HardConflict, chairman.Decision));
        Assert.Null(Identity(a, "DJ:90000002").HardConflict); // 18 or 19 as general manager: no adult-only constraint
        Assert.Equal(CaseStatus.InReview, CaseLifecycle.AfterAnalysis(a, CaseStatus.Open)); // GC-01 closes; a pending rule cannot
    }

    [Fact]
    public void AUG_01_02_minimum_role_age_boundary_splits_the_two_profiles()
    {
        // Born 1977/3/18: at most 13 in 1990/7 (chairman), at most 14 in 1991/3 (general manager, month precision).
        var (_, a) = Augment("GC-01", [("客戶-背景資料.txt", "1985/3/18", "1977/3/18")]);
        var chairman = Identity(a, "DJ:90000001");
        Assert.Equal((ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.NoMatch), (chairman.HardConflict, chairman.Decision));
        var manager = Identity(a, "DJ:90000002");
        Assert.Null(manager.HardConflict); // 14 is not below MinimumRoleAge, and 總經理 is not adult-only
        Assert.Equal((6, IdentityDecision.Review), (manager.Stage3Row, manager.Decision));
        Assert.Equal(CaseStatus.InReview, CaseLifecycle.AfterAnalysis(a, CaseStatus.Open));
    }

    [Fact]
    public void AUG_01_03_plausible_age_removes_the_hard_conflict_and_adds_no_support()
    {
        var (_, a) = Augment("GC-01", [("客戶-背景資料.txt", "1985/3/18", "1960/3/18")]);
        foreach (var key in new[] { "DJ:90000001", "DJ:90000002" })
        {
            var id = Identity(a, key);
            Assert.Null(id.HardConflict);
            Assert.Equal((6, IdentityDecision.Review), (id.Stage3Row, id.Decision)); // temporal plausibility is not support
        }
        Assert.All(a.Hits, h => Assert.Equal(ScreeningAssessment.Review, h.PairResult));
    }

    // GC-02: Taiwanese customer 林美玲 born 1975/9/2; Profile SIP / Fraud, keywords Fraud and Tax Evasion, no DOB;
    // news of 2025/3/12 says the case is under investigation (分案偵辦).

    private const string Profile21 = "名單資料_90000021.txt";
    private const string News21 = "新聞資訊_90000021.txt";

    private static HitResult Hit21(CaseAnalysis a) => a.Hits.Single(h => h.Profile.ProfileKey.ToString() == "DJ:90000021");

    [Fact]
    public void AUG_02_01_month_precision_dob_agreement_is_medium_support_row_4()
    {
        var (_, a) = Augment("GC-02", [Before(Profile21, "狀態:\tActive", "日期:\n編號\t類型\t日期\n1\tDate of Birth\t1975/9")]);
        var id = Hit21(a).Identity;
        Assert.Equal((Partial, Strength.Medium), (id.Evidence[EvidenceGroup.DateOfBirth].Status, id.Evidence[EvidenceGroup.DateOfBirth].Strength));
        Assert.Equal((4, IdentityDecision.ProbableMatch), (id.Stage3Row, id.Decision));
        Assert.Contains(ReasonCodes.NoBilateralDirectIdentifier, id.ReasonCodes); // month precision is not a direct identifier
    }

    [Fact]
    public void AUG_02_02_year_only_dob_conflict_is_dob_conflict_not_full_dob_conflict()
    {
        // More than two years off at year precision: the validated DOB conflict (2026-11-27), stage 1 NO_MATCH.
        var (_, a) = Augment("GC-02", [Before(Profile21, "狀態:\tActive", "日期:\n編號\t類型\t日期\n1\tDate of Birth\t1980")]);
        var id = Hit21(a).Identity;
        Assert.Equal(((int?)null, IdentityDecision.NoMatch, ReasonCodes.DobConflict), (id.Stage3Row, id.Decision, id.HardConflict));
        Assert.Equal([ReasonCodes.DobConflict], id.ReasonCodes);
    }

    [Fact]
    public void AUG_02_03_stated_age_consistent_with_the_customer_is_compatible_not_support()
    {
        var (_, a) = Augment("GC-02", [(News21, "負責人林美玲涉嫌", "負責人林美玲（49歲）涉嫌")]);
        var id = Hit21(a).Identity;
        var age = id.Evidence[EvidenceGroup.StatedAge];
        Assert.Equal((Exact, Direction.Neutral, ReasonCodes.AgeCompatibleAtReport), (age.Status, age.Direction, age.Detail));
        Assert.Equal((6, IdentityDecision.Review), (id.Stage3Row, id.Decision)); // unchanged from GC-02
    }

    [Fact]
    public void AUG_02_04_stated_age_far_from_the_customer_concludes_no_match()
    {
        // The Profile has no DOB: the only stated value is more than two years off, the validated hard conflict (user, 2026-11-27).
        var (_, a) = Augment("GC-02", [(News21, "負責人林美玲涉嫌", "負責人林美玲（30歲）涉嫌")]);
        var id = Hit21(a).Identity;
        Assert.Equal((ComparisonStatus.Conflict, ReasonCodes.AgeDifferenceAtReport), (id.Evidence[EvidenceGroup.StatedAge].Status, id.Evidence[EvidenceGroup.StatedAge].Detail));
        Assert.Equal((ReasonCodes.StatedDobConflict, (int?)null, IdentityDecision.NoMatch), (id.HardConflict, id.Stage3Row, id.Decision));
        Assert.Equal([ReasonCodes.StatedDobConflict], id.ReasonCodes);
    }

    [Fact]
    public void AUG_02_05_indictment_in_the_news_sets_legal_stage_indicted()
    {
        var (_, a) = Augment("GC-02", [(News21, "檢方已分案偵辦", "檢方已依詐欺罪嫌起訴")]);
        var condition = Assert.Single(Hit21(a).Conditions);
        Assert.Equal((ListType.AdverseMedia, LegalStage.Indicted), (condition.Type, condition.LegalStage));
        Assert.Equal(AmlRelevance.Uncertain, condition.AmlRelevance); // ② is not decided by extraction
    }

    [Fact]
    public void AUG_02_06_money_laundering_keyword_adds_a_risk_category()
    {
        var (_, a) = Augment("GC-02", [(Profile21, "關鍵字:\tFraud; Tax Evasion", "關鍵字:\tFraud; Tax Evasion; Money Laundering")]);
        Assert.Equal(["FRAUD", "TAX_EVASION", "MONEY_LAUNDERING"], Assert.Single(Hit21(a).Conditions).RiskCategories);
    }

    [Fact]
    public void AUG_02_07_unmapped_category_is_unknown_and_keeps_every_relevance_check_open()
    {
        var (_, a) = Augment("GC-02", [(Profile21, "Special Interest Person (SIP)\tFraud", "Special Interest Person (SIP)\tGambling")]);
        var hit = Hit21(a);
        var condition = Assert.Single(hit.Conditions);
        Assert.Equal((ListType.Unknown, ConditionStatus.Unknown), (condition.Type, condition.Status));
        Assert.Equal((ScreeningAssessment.Review, true), (hit.PairResult, hit.PairReasonCodes.Contains(AssessmentPolicy.SourceConditionUnknown)));
        Assert.Null(hit.Disposition.Recommendation); // Taiwanese customer: no foreign PEP presumption
        Assert.Contains(DispositionPolicy.EmploymentRelevance, hit.Disposition.PendingChecks);
        Assert.Contains(DispositionPolicy.RegionRelevance, hit.Disposition.PendingChecks);
    }

    [Fact]
    public void AUG_02_08_near_name_is_partial_and_never_support()
    {
        var (_, a) = Augment("GC-02",
        [
            (Profile21, "OSN\t林美玲", "OSN\t林美齡"),
            (Profile21, "1\tMei-Ling\tLin", "1\tMei-Lin\tLin"),
        ]);
        var id = Hit21(a).Identity;
        var name = id.Evidence[EvidenceGroup.Name];
        Assert.Equal((Direction.Prerequisite, Partial), (name.Direction, name.Status));
        Assert.StartsWith("NOT_IDENTICAL_AFTER_NORMALIZATION", name.Detail, StringComparison.Ordinal);
        Assert.Equal((6, IdentityDecision.Review), (id.Stage3Row, id.Decision));
    }

    [Fact]
    public void AUG_02_09_judgment_naming_the_person_is_convicted()
    {
        var (_, a) = Augment("GC-02", [(News21, "檢方已分案偵辦", "法院一審判處林美玲有期徒刑二年")]);
        Assert.Equal(LegalStage.Convicted, Assert.Single(Hit21(a).Conditions).LegalStage);
    }

    [Fact]
    public void AUG_02_10_a_co_defendants_sentence_is_not_attributed()
    {
        var (_, a) = Augment("GC-02", [(News21, "檢方已分案偵辦。", "檢方已起訴。同案另一名被告已判處有期徒刑二年。")]);
        Assert.Equal(LegalStage.Indicted, Assert.Single(Hit21(a).Conditions).LegalStage);
    }

    [Fact]
    public void AUG_02_11_stated_age_in_chinese_numerals_is_compared()
    {
        var (_, a) = Augment("GC-02", [(News21, "負責人林美玲涉嫌", "負責人林美玲（四十九歲）涉嫌")]);
        Assert.Equal(ReasonCodes.AgeCompatibleAtReport, Hit21(a).Identity.Evidence[EvidenceGroup.StatedAge].Detail);
    }

    [Fact]
    public void AUG_02_12_unparseable_customer_dob_is_disclosed()
    {
        var (input, a) = Augment("GC-02", [("客戶-背景資料.txt", "1975/9/2", "1975/9/2 (est.)")]);
        Assert.Contains("UNPARSEABLE:出生日期", input.Subject.Findings);
        Assert.Equal(ComparisonStatus.SubjectMissing, Hit21(a).Identity.Evidence[EvidenceGroup.DateOfBirth].Status);
    }

    // AUG-02-15 to 20: the news names the Profile person as a judgment does, with gender and birth date in a bracket.
    // The customer is a woman born 1975/9/2 (民國64年9月2日); GC-02 itself is row 6.
    private static (string, string, string) Stated(string bracket) => (News21, "負責人林美玲涉嫌", $"負責人林美玲（{bracket}）涉嫌");
    private static readonly (string, string, string) ProfileBornAsTheCustomer = Before(Profile21, "狀態:\tActive", "日期:\n編號\t類型\t日期\n1\tDate of Birth\t1975/9/2");

    [Fact]
    public void AUG_02_15_a_birth_date_in_the_news_that_agrees_is_medium_support_row_5()
    {
        var (_, a) = Augment("GC-02", [Stated("女，民國64年9月2日生")]);
        var id = Hit21(a).Identity;
        var birth = id.Evidence[EvidenceGroup.StatedBirthDate];
        Assert.Equal((Direction.Support, Exact, Strength.Medium, ReasonCodes.NewsBirthDateAgrees), (birth.Direction, birth.Status, birth.Strength, birth.Detail));
        Assert.Equal((Direction.Neutral, ReasonCodes.NewsGenderAgrees), (id.Evidence[EvidenceGroup.StatedGender].Direction, id.Evidence[EvidenceGroup.StatedGender].Detail));
        Assert.Equal((5, IdentityDecision.Review, ReasonCodes.PartialSupportOnly), (id.Stage3Row, id.Decision, id.ReasonCodes[0])); // GC-02 is row 6
        Assert.Contains(ReasonCodes.NoBilateralDirectIdentifier, id.ReasonCodes); // a news date is no direct identifier
    }

    [Fact]
    public void AUG_02_16_a_birth_date_in_the_news_more_than_two_years_off_concludes_no_match()
    {
        // 1981-01-01 against 1975-09-02, and the Profile has no DOB: the validated hard conflict (user, 2026-11-27).
        var (input, a) = Augment("GC-02", [Stated("女，民國70年1月1日生")]);
        var id = Hit21(a).Identity;
        var summary = Assert.Single(Core.Cases.Explanation.ExplanationBuilder.Build(input, a).Hits).Summary.AgreementsAndDifferences;
        Assert.Contains("不一致：新聞所載出生日期；", summary, StringComparison.Ordinal); // the reviewer is told what concluded
        Assert.Equal((ReasonCodes.StatedDobConflict, (int?)null, IdentityDecision.NoMatch), (id.HardConflict, id.Stage3Row, id.Decision));
        Assert.Equal((Direction.Conflict, ReasonCodes.NewsBirthDateDifference), (id.Evidence[EvidenceGroup.StatedBirthDate].Direction, id.Evidence[EvidenceGroup.StatedBirthDate].Detail));
        Assert.Equal(ScreeningAssessment.NoHit, Hit21(a).PairResult);
    }

    [Fact]
    public void AUG_02_17_the_profiles_own_birth_date_agreeing_makes_row_4_and_the_news_adds_nothing()
    {
        var (_, a) = Augment("GC-02", [ProfileBornAsTheCustomer, Stated("女，民國64年9月2日生")]);
        var id = Hit21(a).Identity;
        Assert.Equal((Direction.Neutral, ReasonCodes.NewsBirthDateAgrees), (id.Evidence[EvidenceGroup.StatedBirthDate].Direction, id.Evidence[EvidenceGroup.StatedBirthDate].Detail));
        Assert.Equal((Direction.Support, Strength.High), (id.Evidence[EvidenceGroup.DateOfBirth].Direction, id.Evidence[EvidenceGroup.DateOfBirth].Strength));
        Assert.Equal((4, IdentityDecision.ProbableMatch), (id.Stage3Row, id.Decision)); // counted twice it would be row 3
        Assert.Equal(ReviewPriority.High, Hit21(a).ReviewPriority);
        Assert.DoesNotContain(AssessmentPolicy.AttachedNewsDisagreesWithProfile, Hit21(a).PairReasonCodes);
    }

    [Fact]
    public void AUG_02_18_a_news_date_against_an_agreeing_profile_date_is_shown_not_a_conflict()
    {
        var (input, a) = Augment("GC-02", [ProfileBornAsTheCustomer, Stated("女，民國70年1月1日生")]);
        var id = Hit21(a).Identity;
        var birth = id.Evidence[EvidenceGroup.StatedBirthDate];
        Assert.Equal((Direction.Neutral, Uncertain, ReasonCodes.NewsBirthDateDifference), (birth.Direction, birth.Status, birth.Detail));
        Assert.Equal((4, IdentityDecision.ProbableMatch), (id.Stage3Row, id.Decision));
        // The reviewer is told: the two sources disagree, so the news may be another person's, and the pair is not first in line.
        Assert.Equal(ReviewPriority.Normal, Hit21(a).ReviewPriority);
        Assert.Contains(AssessmentPolicy.AttachedNewsDisagreesWithProfile, Hit21(a).PairReasonCodes);
        var summary = Aml.Core.Cases.Explanation.ExplanationBuilder.Build(input, a).Hits.Single(h => h.ProfileKey == Hit21(a).Profile.ProfileKey).Summary;
        Assert.EndsWith("來源不一致：新聞所載出生日期與名單記錄不同，附加新聞可能不是這位名單人物的。", summary.AgreementsAndDifferences);
        Assert.Contains("ATTACHED_NEWS_DISAGREES_WITH_PROFILE", summary.Conclusion);
    }

    [Fact]
    public void AUG_02_19_a_news_gender_against_an_agreeing_profile_gender_is_shown_not_a_conflict()
    {
        var (_, a) = Augment("GC-02", [Stated("男")]);
        var id = Hit21(a).Identity;
        var gender = id.Evidence[EvidenceGroup.StatedGender];
        Assert.Equal((Direction.Neutral, Uncertain, ReasonCodes.NewsGenderDifference), (gender.Direction, gender.Status, gender.Detail));
        Assert.Equal((6, IdentityDecision.Review), (id.Stage3Row, id.Decision)); // unchanged from GC-02
        Assert.DoesNotContain(ReasonCodes.NewsGenderDifference, id.ReasonCodes);
        Assert.Equal(ReviewPriority.Low, Hit21(a).ReviewPriority); // already last in line; the reviewer is still told
        Assert.Contains(AssessmentPolicy.AttachedNewsDisagreesWithProfile, Hit21(a).PairReasonCodes);
    }

    [Fact]
    public void AUG_02_20_the_same_national_id_outranks_a_news_birth_date_that_differs()
    {
        const string nationalId = "A223456781"; // valid number with a gender digit consistent with the fixture
        var (_, a) = Augment("GC-02",
            [Before(Profile21, "狀態:\tActive", $"身分證明:\n編號\t類型\t號碼\t國家\n1\tNational ID\t{nationalId}\tTaiwan"), Stated("女，民國70年1月1日生")],
            subject: s => s with { Document = new Document("TW_NATIONAL_ID", nationalId, "TW") });
        var id = Hit21(a).Identity;
        Assert.Equal((2, IdentityDecision.ProbableMatch), (id.Stage3Row, id.Decision));
        Assert.Equal([ReasonCodes.UniqueIdentifierAgreement, ReasonCodes.NewsBirthDateDifference], id.ReasonCodes);
    }

    [Fact]
    public void AUG_02_21_a_judgments_party_lines_give_the_same_reading()
    {
        // The party block of a judgment: name, gender and birth date on one line, ID number and residence on the next two.
        var (_, a) = Augment("GC-02", [Before(News21, "負責人林美玲涉嫌", "被告 林美玲 女 民國64年9月2日生\n身分證統一編號：A223456788號\n住臺北市○○區○○路1號")]);
        var id = Hit21(a).Identity;
        var birth = id.Evidence[EvidenceGroup.StatedBirthDate];
        Assert.Equal((Direction.Support, Exact, Strength.Medium, ReasonCodes.NewsBirthDateAgrees), (birth.Direction, birth.Status, birth.Strength, birth.Detail));
        Assert.Equal(ReasonCodes.NewsGenderAgrees, id.Evidence[EvidenceGroup.StatedGender].Detail);
        Assert.Equal(SubjectMissing, id.Evidence[EvidenceGroup.Document].Status); // as GC-02; the number in news is never compared
        Assert.Equal((5, IdentityDecision.Review), (id.Stage3Row, id.Decision));
    }

    [Theory]
    [InlineData("林美玲犯詐欺取財罪，處有期徒刑一年。\n王大明無罪。", LegalStage.Convicted)]
    [InlineData("王大明犯詐欺取財罪，處有期徒刑一年。\n林美玲無罪。", LegalStage.Acquitted)]
    public void AUG_02_22_a_judgments_order_gives_the_profile_persons_own_outcome(string order, LegalStage stage)
    {
        var judgment = $"被告 林美玲\n被告 王大明\n上列被告因詐欺案件，經檢察官提起公訴，本院判決如下：\n主 文\n{order}\n理 由\n被告二人被訴詐欺取財。";
        var (_, a) = Augment("GC-02", [(News21, "檢方已分案偵辦。", judgment)]);
        Assert.Equal(stage, Assert.Single(Hit21(a).Conditions).LegalStage);
    }

    // GC-03: Vietnamese customer and Profile (citizenship Viet Nam), active official wanted list, PROBABLE_MATCH.

    private static readonly (string, string, string) ToPep =
        ("名單資料_90000031.txt", "1\tOther Official List\t", "1\tPolitically Exposed Person\t");

    [Fact]
    public void AUG_03_01_foreign_pep_is_presumed_on_list_article_22_1()
    {
        var (_, a) = Augment("GC-03", [ToPep]);
        var hit = Assert.Single(a.Hits);
        Assert.Equal(ListType.Pep, Assert.Single(hit.Conditions).Type);
        Assert.Equal(IdentityDecision.ProbableMatch, hit.Identity.Decision); // unchanged by the presumption
        Assert.Equal((Recommendation.OnList, DispositionPolicy.ForeignPepPresumption), (hit.Disposition.Recommendation, hit.Disposition.ReasonCodes[0]));
    }

    [Fact]
    public void AUG_03_02_foreign_pep_with_customer_nationality_missing_needs_confirmation()
    {
        var (_, a) = Augment("GC-03",
        [
            ToPep,
            ("客戶-背景資料.txt", "國籍 1\nViet Nam", "國籍 1\n-"),
        ]);
        var hit = Assert.Single(a.Hits);
        Assert.Null(hit.Disposition.Recommendation);
        Assert.Equal(DispositionPolicy.ConfirmNationality, hit.Disposition.PendingChecks[0]);
    }

    [Fact]
    public void AUG_03_03_former_pep_keeps_the_presumption()
    {
        var (_, a) = Augment("GC-03", [("名單資料_90000031.txt", "1\tOther Official List\t", "1\tPolitically Exposed Person\tFormer PEP")]);
        var hit = Assert.Single(a.Hits);
        Assert.Equal((ListType.Pep, "FORMER_PEP"), (Assert.Single(hit.Conditions).Type, hit.Conditions[0].PepType));
        Assert.Equal(Recommendation.OnList, hit.Disposition.Recommendation);
    }

    [Fact]
    public void AUG_03_04_pep_with_a_taiwanese_customer_gets_no_presumption()
    {
        var (_, a) = Augment("GC-03", [ToPep, ("客戶-背景資料.txt", "國籍 1\nViet Nam", "國籍 1\nTaiwan")]);
        var hit = Assert.Single(a.Hits);
        Assert.Equal(ComparisonStatus.Conflict, hit.Identity.Evidence[EvidenceGroup.Nationality].Status);
        Assert.Equal((5, IdentityDecision.Review), (hit.Identity.Stage3Row, hit.Identity.Decision)); // prerequisites disagree: row 4 out
        Assert.Null(hit.Disposition.Recommendation);
        Assert.Equal(DispositionPolicy.NotDetermined, hit.Disposition.ReasonCodes[^1]);
        Assert.DoesNotContain(DispositionPolicy.ConfirmNationality, hit.Disposition.PendingChecks);
    }

    [Fact]
    public void AUG_03_05_pep_profile_without_dob_needs_an_identity_check()
    {
        var (_, a) = Augment("GC-03", [ToPep, ("名單資料_90000031.txt", "1\tDate of Birth\t1992\n", "")]);
        var hit = Assert.Single(a.Hits);
        Assert.Equal(ComparisonStatus.ProfileMissing, hit.Identity.Evidence[EvidenceGroup.DateOfBirth].Status);
        Assert.Contains(DispositionPolicy.IdentityCheck, hit.Disposition.PendingChecks);
    }

    [Fact]
    public void AUG_03_06_rca_has_no_presumption_and_an_undecided_identity_stays_in_review()
    {
        var (_, a) = Augment("GC-03", [("名單資料_90000031.txt", "1\tOther Official List\t", "1\tRelative or Close Associate (RCA)\t")]);
        var hit = Assert.Single(a.Hits);
        var condition = Assert.Single(hit.Conditions);
        Assert.Equal((ListType.Rca, "RCA_UNCONFIRMED"), (condition.Type, condition.PepType));
        Assert.Equal(ScreeningAssessment.Review, hit.PairResult);
        Assert.Null(hit.Disposition.Recommendation); // ① covers PEP only
    }

    [Fact]
    public void AUG_03_07_active_named_sanction_measure_is_a_high_priority_hit()
    {
        var (_, a) = Augment("GC-03",
        [
            ("名單資料_90000031.txt", "1\tOther Official List\t", "1\tSanctions Lists\t"),
            ("名單資料_90000031.txt", "Example Provincial Police\tWanted Persons List", "Example Ministry of Finance\tExample Sanctions List"),
        ]);
        var hit = Assert.Single(a.Hits);
        var condition = Assert.Single(hit.Conditions);
        Assert.Equal((ListType.Sanction, ConditionStatus.Hit), (condition.Type, condition.Status));
        Assert.Equal(("Example Sanctions List", "Example Ministry of Finance"), (condition.Program, condition.Jurisdiction));
        Assert.Equal((ScreeningAssessment.Review, ReviewPriority.High), (hit.PairResult, hit.ReviewPriority));
    }

    [Fact]
    public void AUG_03_08_sanction_without_an_active_measure_is_unknown()
    {
        var (_, a) = Augment("GC-03",
        [
            ("名單資料_90000031.txt", "1\tOther Official List\t", "1\tSanctions Lists\t"),
            ("名單資料_90000031.txt", "Wanted Persons List\tActive", "Wanted Persons List\tDelisted"),
        ]);
        var hit = Assert.Single(a.Hits);
        var condition = Assert.Single(hit.Conditions);
        Assert.Equal((ConditionStatus.Unknown, SourceConditions.SanctionMeasureNotConfirmed), (condition.Status, condition.ReasonCodes[0]));
        Assert.Contains(AssessmentPolicy.SourceConditionUnknown, hit.PairReasonCodes);
        Assert.Equal(ScreeningAssessment.Review, hit.PairResult);
    }

    [Fact]
    public void AUG_03_09_inactive_wanted_list_is_not_described_as_wanted()
    {
        var (_, a) = Augment("GC-03", [("名單資料_90000031.txt", "Wanted Persons List\tActive", "Wanted Persons List\tRemoved")]);
        var condition = Assert.Single(Assert.Single(a.Hits).Conditions);
        Assert.Equal((ListType.OtherOfficialList, LegalStage.Unknown), (condition.Type, condition.LegalStage));
    }

    [Fact]
    public void AUG_03_10_address_country_contradicting_the_text_is_a_field_conflict()
    {
        var (input, _) = Augment("GC-03", [("客戶-聯絡資料.txt", "國家\nTaiwan", "國家\nViet Nam")]);
        Assert.Contains("FIELD_CONFLICT:永久地址", input.Subject.Findings);
        Assert.Equal("VN", Assert.Single(input.Subject.Addresses).Country); // both facts kept: the field says VN, the text stays Taiwanese
    }

    // Source flags. Column order assumed (… Is RCA?, Name Property, PEP, 黑名單, 負面新聞); the samples stop at Is RCA?.

    private const string Case03Row1 = "1\tNguyễn Thị Hồng Nhung\t100\tDJ PRIMARY\t90000031\t未符合\t符合\t確認後符合\t不是";
    private const string Case03Row2 = "2\tNguyen Thi Hong Nhung\t100\tDJ ALT\t90000031\t未符合\t符合\t確認後符合\t不是";

    [Fact]
    public void AUG_03_11_pep_flag_wins_over_the_category_and_records_the_conflict()
    {
        var (_, a) = Augment("GC-03", [("案件資訊.txt", Case03Row1, Case03Row1 + "\t是\t否\t否")]);
        var hit = Assert.Single(a.Hits);
        var pep = hit.Conditions.Single(c => c.Type == ListType.Pep);
        Assert.Equal((ConditionStatus.Hit, ConditionBasis.Flag), (pep.Status, pep.Basis));
        Assert.Contains(SourceConditions.FlagCategoryConflict, pep.ReasonCodes); // the category said Other Official List
        Assert.Contains(hit.Conditions, c => c.Status == ConditionStatus.NotHit); // NO is a value: 黑名單 and 負面新聞 NOT_HIT
        Assert.Equal(Recommendation.OnList, hit.Disposition.Recommendation); // ① on the flag
    }

    [Fact]
    public void AUG_03_12_all_flags_no_is_not_applicable()
    {
        var (_, a) = Augment("GC-03",
            [("案件資訊.txt", Case03Row1, Case03Row1 + "\t否\t否\t否"), ("案件資訊.txt", Case03Row2, Case03Row2 + "\t否\t否\t否")]);
        var hit = Assert.Single(a.Hits);
        Assert.All(hit.Conditions, c => Assert.Equal(ConditionStatus.NotHit, c.Status));
        Assert.Equal(ScreeningAssessment.NotApplicable, hit.PairResult);
    }

    [Fact]
    public void AUG_03_13_unparseable_flag_is_unknown()
    {
        var (_, a) = Augment("GC-03", [("案件資訊.txt", Case03Row1, Case03Row1 + "\t待確認\t否\t否")]);
        var pep = Assert.Single(a.Hits).Conditions.Single(c => c.Type == ListType.Pep);
        Assert.Equal((ConditionStatus.Unknown, true), (pep.Status, pep.ReasonCodes.Contains(SourceConditions.FlagUnparseable)));
    }

    [Fact]
    public void AUG_03_14_blacklist_flag_takes_its_type_from_the_official_list_entry()
    {
        var (_, a) = Augment("GC-03", [("案件資訊.txt", Case03Row1, Case03Row1 + "\t否\t是\t否")]);
        var listed = Assert.Single(a.Hits).Conditions.Single(c => c.Status == ConditionStatus.Hit);
        Assert.Equal((ListType.OfficialWantedList, LegalStage.Wanted, ConditionBasis.Flag), (listed.Type, listed.LegalStage, listed.Basis));
    }

    [Fact]
    public void AUG_02_13_adverse_news_on_non_predicate_conduct_is_unrelated_and_set_aside()
    {
        var (_, a) = Augment("GC-02",
        [
            (Profile21, "1\tSpecial Interest Person (SIP)\tFraud", "1\tAdverse Media\t"),
            (Profile21, "關鍵字:\tFraud; Tax Evasion\n", ""),
            (News21, "貿易商虛開發票逃漏稅", "貿易商負責人酒駕"),
            (News21, "負責人涉詐欺", "移送法辦"),
            (News21, "一家貿易公司負責人林美玲涉嫌以虛設交易詐取貨款，並開立不實發票逃漏稅捐，檢方已分案偵辦", "林美玲酒後駕車肇事，警方依公共危險罪移送"),
        ]);
        var hit = Hit21(a);
        var condition = Assert.Single(hit.Conditions);
        Assert.Equal((ListType.AdverseMedia, AmlRelevance.Unrelated), (condition.Type, condition.AmlRelevance));
        Assert.Equal((Recommendation.NotOnList, DispositionPolicy.AdverseUnrelated), (hit.Disposition.Recommendation, hit.Disposition.ReasonCodes[0]));
        Assert.Equal(IdentityDecision.Review, hit.Identity.Decision); // ② says nothing about identity
    }

    [Fact]
    public void AUG_02_14_fraud_is_never_unrelated()
    {
        var (_, a) = Augment("GC-02", [(News21, "檢方已分案偵辦", "林美玲另涉酒駕")]);
        Assert.Equal(AmlRelevance.Uncertain, Assert.Single(Hit21(a).Conditions).AmlRelevance); // FRAUD category stays a predicate
    }

    [Fact]
    public void AUG_01_04_year_only_role_date_downgrades_the_validated_conflict_to_review()
    {
        var (input, a) = Augment("GC-01", [("名單資料_90000001.txt", "1\t董事長\t宏遠投資股份有限公司\t1990/7\t1995/12", "1\t董事長\t宏遠投資股份有限公司\t1990\t1995/12")]);
        var chairman = Identity(a, "DJ:90000001");
        Assert.Equal((ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.Review), (chairman.HardConflict, chairman.Decision));
        Assert.Equal([ReasonCodes.ImpossibleAgeAtReportedEvent, ReasonCodes.SourceQualityDowngrade], chairman.ReasonCodes);
        Assert.Equal(IdentityDecision.NoMatch, Identity(a, "DJ:90000002").Decision); // the other Profile is unaffected
        // The explanation says the conflict was held for review, not that it excludes.
        var gaps = Core.Cases.Explanation.ExplanationBuilder.Build(input, a).Hits.Single(h => h.ProfileKey.ToString() == "DJ:90000001").Summary.KeyEvidenceOrGaps;
        Assert.StartsWith("硬衝突 IMPOSSIBLE_AGE_AT_REPORTED_EVENT，但來源品質有疑慮", gaps, StringComparison.Ordinal);
        Assert.DoesNotContain("足以排除", gaps, StringComparison.Ordinal);
    }

    [Fact]
    public void AUG_12_05_the_2026_10_14_ruling_is_flagged_without_a_recommendation()
    {
        var (_, a) = Augment("GC-12", []);
        var d = Assert.Single(a.Hits).Disposition;
        Assert.Null(d.Recommendation); // GC-12 expected: recommendation NONE
        Assert.Contains(DispositionPolicy.Ruling20261014MayApply, d.ReasonCodes);
    }

    // HTML input: the same GC-03 facts as HTML pages give the same result as the .txt export.

    private const string Customer03Html = """
        <html><body><h2>基本資料</h2><table>
        <tr><th>客戶號碼</th><td>AC12345678</td></tr>
        <tr><th>性別</th><td><select><option>男</option><option selected>女</option></select></td></tr>
        <tr><th>客戶名稱</th><td><input type="text" value="NGUYEN THI HONG NHUNG"></td></tr>
        <tr><th>出生日期</th><td>1992/4/10</td></tr>
        <tr><th>證件種類</th><td>居留證</td></tr>
        <tr><th>國籍 1</th><td>Viet Nam</td></tr>
        <tr><th>本地名稱</th><td>-</td></tr>
        <tr><th>證件號碼</th><td>AC12345678</td></tr>
        <tr><th>國籍 2</th><td>-</td></tr>
        </table><h2>詳細資料</h2><table>
        <tr><th>客戶類型</th><td>個人</td></tr>
        <tr><th>職業</th><td>製造業(3)</td></tr>
        </table></body></html>
        """;

    private const string Profile03Html = """
        <html><body><table>
        <tr><th>Profile_ID</th><td>90000031</td></tr>
        <tr><th>記錄類型</th><td>Person</td></tr>
        <tr><th>性別</th><td>Female</td></tr>
        <tr><th>已故?</th><td>False</td></tr>
        <tr><th>狀態</th><td>Active</td></tr>
        </table>
        <h3>主要名稱</h3><table><tr><th>編號</th><th>名字</th><th>姓</th></tr><tr><td>1</td><td>Thị Hồng Nhung</td><td>Nguyễn</td></tr></table>
        <h3>拼寫變化</h3><table><tr><th>編號</th><th>名字</th><th>姓</th></tr><tr><td>1</td><td>Thi Hong Nhung</td><td>Nguyen</td></tr></table>
        <h3>國家資料</h3><table><tr><th>編號</th><th>類型</th><th>國家</th></tr>
          <tr><td>1</td><td>Citizenship</td><td>Viet Nam</td></tr><tr><td>2</td><td>Resident of</td><td>Viet Nam</td></tr></table>
        <h3>地址</h3><table><tr><th>編號</th><th>地址</th><th>城市</th><th>國家</th></tr>
          <tr><td>1</td><td>Thôn Example, Xã An Hòa</td><td>Tỉnh Example</td><td>Viet Nam</td></tr></table>
        <h3>日期</h3><table><tr><th>編號</th><th>類型</th><th>日期</th></tr><tr><td>1</td><td>Date of Birth</td><td>1992</td></tr></table>
        <h3>類別</h3><table><tr><th>編號</th><th>描述1</th><th>描述2</th></tr><tr><td>1</td><td>Other Official List</td><td></td></tr></table>
        <h3>名單資訊</h3><table><tr><th>機關</th><th>名單</th><th>狀態</th><th>決定日期</th><th>罪名</th></tr>
          <tr><td>Example Provincial Police</td><td>Wanted Persons List</td><td>Active</td><td>2024/6/30</td><td>Fraud</td></tr></table>
        </body></html>
        """;

    [Fact]
    public void AUG_03_15_html_pages_give_the_same_result_as_the_export()
    {
        var (input, a) = Augment("GC-03", [], removeFiles: ["客戶-背景資料.txt", "名單資料_90000031.txt"],
            addFiles: new Dictionary<string, string> { ["客戶-背景資料.html"] = Customer03Html, ["名單資料_90000031.html"] = Profile03Html });
        Assert.Equal(Gender.Female, input.Subject.Gender); // the selected option, not the first
        var (export, _) = Augment("GC-03", []);
        var (s, es) = (input.Subject, export.Subject);
        Assert.Equal(es.Names, s.Names);
        Assert.Equal((es.Gender, es.DateOfBirth, es.Document, es.Occupation, es.PartyType), (s.Gender, s.DateOfBirth, s.Document, s.Occupation, s.PartyType));
        Assert.Equal(es.Nationalities, s.Nationalities);
        Assert.Equal(es.Findings, s.Findings);
        var (p, ep) = (input.Profiles[new("90000031")], export.Profiles[new("90000031")]);
        Assert.Equal((ep.ProfileKey, ep.Gender, ep.RecordType, ep.OfficialList), (p.ProfileKey, p.Gender, p.RecordType, p.OfficialList));
        Assert.Equal(ep.Names, p.Names);
        Assert.Equal(ep.DatesOfBirth, p.DatesOfBirth);
        Assert.Equal(ep.Citizenship, p.Citizenship);
        Assert.Equal(ep.AddressCountries, p.AddressCountries);
        Assert.Equal(ep.AddressLines, p.AddressLines);
        Assert.Equal(ep.Categories, p.Categories);
        Assert.Equal(ep.Findings, p.Findings);
        var hit = Assert.Single(a.Hits);
        Assert.Equal((ListType.OfficialWantedList, LegalStage.Wanted), (Assert.Single(hit.Conditions).Type, hit.Conditions[0].LegalStage));
        Assert.Equal((4, IdentityDecision.ProbableMatch), (hit.Identity.Stage3Row, hit.Identity.Decision));
        Assert.Contains("名單資料_90000031.html", input.SourceHashes!.Keys); // the raw page is hashed
        Assert.DoesNotContain(input.Subject.Findings, f => f.StartsWith("UNSUPPORTED_ATTACHMENT", StringComparison.Ordinal));
    }

    [Fact]
    public void AUG_03_16_html_case_table_reads_flag_checkboxes()
    {
        const string html = """
            <html><body><table>
            <tr><th>編號</th><th>被偵測到的名字</th><th>資料類別</th><th>關聯方參考號碼</th><th>資料來源</th><th>是否符合名單？</th></tr>
            <tr><td>1</td><td>NGUYEN THI HONG NHUNG</td><td>客戶</td><td></td><td>客戶名稱</td><td>符合</td></tr>
            </table><h3>疑似符合的名單資料</h3><table>
            <tr><th rowspan="2">編號</th><th rowspan="2">姓名/名稱</th><th rowspan="2">相似度分數</th><th rowspan="2">SDN禁制類別</th><th rowspan="2">名單資料編號</th>
              <th colspan="2">是否符合名單？</th><th rowspan="2">理由</th><th rowspan="2">Is RCA?</th><th colspan="3">Name Property</th></tr>
            <tr><th>全不符合</th><th>全符合</th><th>PEP</th><th>黑名單</th><th>負面新聞</th></tr>
            <tr><td>1</td><td>Nguyen Thi Hong Nhung</td><td>100</td><td>DJ ALT</td><td>90000031</td><td>未符合</td><td>符合</td><td>確認後符合</td><td><input type="checkbox"></td>
              <td><input type="checkbox" checked></td><td><input type="checkbox"></td><td><input type="checkbox"></td></tr>
            </table></body></html>
            """;
        var (input, a) = Augment("GC-03", [], removeFiles: ["案件資訊.txt"], addFiles: new Dictionary<string, string> { ["案件資訊.html"] = html });
        Assert.False(Assert.Single(input.Rows).IsRca); // unchecked Is RCA? reads 否
        Assert.Contains(Assert.Single(a.Hits).Conditions, c => c.Type == ListType.Pep && c.Status == ConditionStatus.Hit && c.Basis == ConditionBasis.Flag);
    }
}
