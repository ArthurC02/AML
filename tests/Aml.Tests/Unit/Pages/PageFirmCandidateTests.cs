using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Tests.Unit.Pages;

/// <summary>
/// A firm a received page's judgment names, as a candidate for a legal-person subject (external-sources.md#a-firm-named-on-a-received-page):
/// screened by the organisation name comparison, an Entity record carrying its name alone, REVIEW by ENTITY_NAME_AGREEMENT, and its
/// condition by a fixed rule from the page's judgment. A natural-person subject is screened as before. Invented names.
/// </summary>
public class PageFirmCandidateTests
{
    private const string PageId = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string Url = "https://news.example.test/a/1";
    private const string Text = "〔本報記者／臺北報導〕鼎盛資產管理公司涉嫌違法吸金，負責人王大明遭臺北地檢署提起公訴。宏遠投資股份有限公司亦遭搜索，鼎盛保本基金停售。";
    private static readonly DateOnly AsOf = new(2026, 11, 27);

    private static ScreenedSubject Company(string name = "鼎盛資產管理股份有限公司") =>
        new(SubjectRole.Customer, null, [name], null, null, ["TW"], null, null, null, null, [], [], PartyType: "法人");

    private static ScreenedSubject Person() =>
        new(SubjectRole.Customer, null, ["王大明"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);

    private static PageJudgment Judged(PageTier tier, params PageParty[] parties) =>
        new(PageJudgmentStatus.Judged, tier == PageTier.NotNegative ? PageCategory.None : PageCategory.Crime, false, tier, parties, "test:0123456789ab");

    private static readonly PageParty[] Parties =
    [
        new("王大明", PagePartyKind.Person),
        new("鼎盛資產管理公司", PagePartyKind.Firm),
        new("鼎盛保本基金", PagePartyKind.Product),
        new("宏遠投資股份有限公司", PagePartyKind.Firm),
        new("鼎盛資產管理股份有限公司高雄分公司", PagePartyKind.Firm),
    ];

    private static PageRecord Page(PageJudgment? judgment) =>
        new(PageId, Url, PageStatus.Read, new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero), null, Url, "text/html", "吸金案起訴",
            new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero), "C0FFEE", Text, PageReadings.Read(PageId, Text, null, []).Persons, [], Judgment: judgment);

    private static CaseInput Input(PageRecord page, ScreenedSubject subject) =>
        new(subject, [], new Dictionary<string, SourceProfile>(), new Dictionary<string, IReadOnlyList<NewsItem>>(), [], Pages: [page]);

    private static string Key(int n) => $"WEB:{PageId}-F{n}";

    [Fact]
    public void A_legal_person_s_page_lists_every_firm_party_and_the_ones_whose_name_agrees_are_hits_reviewed_by_their_own_reason()
    {
        var analysis = CaseAnalyzer.Analyze(Input(Page(Judged(PageTier.Key, Parties)), Company()), AsOf);

        var firms = Assert.Single(analysis.Pages!).Firms!;
        // Two parties agree by a stem of the same length: the earlier is the candidate, the later the same as it.
        Assert.Equal(
            [(Key(1), "鼎盛資產管理公司", OrganisationNameLevel.Stem, (int?)6, true, (string?)null),
             (Key(2), "宏遠投資股份有限公司", OrganisationNameLevel.Different, null, false, null),
             (Key(3), "鼎盛資產管理股份有限公司高雄分公司", OrganisationNameLevel.Stem, 6, false, Key(1))],
            firms.Select(f => (f.ProfileKey, f.Name, f.NameStatus, f.StemLength, f.Candidate, f.SameAs)));
        // The person 王大明 on the page is screened as before and is no candidate of the company.
        Assert.All(analysis.Pages![0].Persons, p => Assert.False(p.Candidate));

        var hit = Assert.Single(analysis.Hits);
        Assert.Equal((Key(1), "Entity", "鼎盛資產管理公司,鼎盛資產管理股份有限公司高雄分公司", 0),
            (hit.Profile.ProfileKey, hit.Profile.RecordType, string.Join(",", hit.Profile.Names), hit.CandidateRows));
        Assert.True(hit.Profile.Gender is null && hit.Profile.DatesOfBirth.Count == 0 && hit.Profile.Citizenship.Count == 0 && (hit.Profile.Documents ?? []).Count == 0);
        Assert.Equal((IdentityDecision.Review, ReasonCodes.EntityNameAgreement, (int?)Stage3Rows.PartialSupport, (double?)null),
            (hit.Identity.Decision, Assert.Single(hit.Identity.ReasonCodes), hit.Identity.Stage3Row, hit.Identity.MatchWeight?.Total));
        Assert.Equal((ComparisonStatus.Partial, EvidenceDetails.OrgNameStem), (hit.Identity.Evidence[EvidenceGroup.Name].Status, hit.Identity.Evidence[EvidenceGroup.Name].Detail));
        var c = Assert.Single(hit.Conditions);
        Assert.Equal((ListType.AdverseMedia, ConditionStatus.Unknown, ConditionBasis.PageJudgment, LegalStage.Unknown, SourceConditions.PageFirmStageNotRead),
            (c.Type, c.Status, c.Basis, c.LegalStage, Assert.Single(c.ReasonCodes)));
        Assert.Equal((ScreeningAssessment.Review, (ReviewPriority?)ReviewPriority.Normal), (hit.PairResult, hit.ReviewPriority));
    }

    // A subject named only in Latin letters against a page that names its firms only in Chinese: every firm is listed as
    // CROSS_SCRIPT (not compared), none is a candidate, so the page makes no hit.
    [Fact]
    public void A_page_firm_written_only_in_another_script_is_listed_and_never_an_agreement()
    {
        var analysis = CaseAnalyzer.Analyze(Input(Page(Judged(PageTier.Key, Parties)), Company("Dingsheng Asset Management Co., Ltd.")), AsOf);

        Assert.Equal(
            [(Key(1), OrganisationNameLevel.CrossScript, (int?)null, false), (Key(2), OrganisationNameLevel.CrossScript, null, false),
             (Key(3), OrganisationNameLevel.CrossScript, null, false)],
            Assert.Single(analysis.Pages!).Firms!.Select(f => (f.ProfileKey, f.NameStatus, f.StemLength, f.Candidate)));
        Assert.Empty(analysis.Hits);
    }

    [Fact]
    public void The_explanation_of_a_page_firm_names_it_as_a_firm_with_the_page_s_category_and_tier_and_compares_names_as_organisations()
    {
        var input = Input(Page(Judged(PageTier.Key, Parties)), Company());
        var analysis = CaseAnalyzer.Analyze(input, AsOf);
        var e = ExplanationBuilder.Build(input, analysis, asOf: AsOf).Hits[0];

        // The condition is written as every hit's is (ExplanationBuilder.Condition), between the two fixed parts.
        Assert.StartsWith($"收到網頁的公司 {Key(1)}[S1]由網頁判斷的模型列為負面事件的當事人（網頁類別 CRIME，層級 KEY），判定為 ADVERSE_MEDIA（條件狀態 UNKNOWN，",
            e.Summary.ExternalData, StringComparison.Ordinal);
        Assert.EndsWith("；網頁沒有此公司的識別碼或其他欄位，只比對名稱；模型列出的當事人只是候選，不是此事件屬於此公司的證據。", e.Summary.ExternalData, StringComparison.Ordinal);
        Assert.DoesNotContain("性別", e.Summary.ExternalData, StringComparison.Ordinal);
        var name = Assert.Single(e.Comparison, r => r.Field == "中文姓名");
        Assert.Equal((ComparisonStatus.Partial, EvidenceDetails.OrgNameStem), (name.Status, name.Difference));
        // The page is cited, not read for the firm: no person or event is read under the firm's name.
        Assert.True(e.NewsDigest is { People.Count: 0, Events.Count: 0 });
        // The score explains with the existing entity rows: nothing invented, the stage not read.
        var score = e.EvidenceScore!;
        Assert.Equal((0m, true), (score.Identity.Total, score.Identity.Applied.Contains("SCORE_CAPPED_ENTITY_RECORD")));
        Assert.Equal((0m, "SCORE_CONDITION_STAGE_UNKNOWN"), (score.Conditions[0].Total, Assert.Single(score.Conditions[0].Applied)));
    }

    // A firm reads nothing about a person from the page: an age and birth date written beside its name are neither read nor
    // shown, the rows that make no sense for a firm say they are not read, and no gender, age or document is named as agreeing.
    [Fact]
    public void A_page_firm_reads_no_stated_age_birth_date_or_gender_from_the_page_text()
    {
        const string text = "〔本報記者／臺北報導〕鼎盛資產管理公司（45歲，1980年5月3日生）涉嫌違法吸金，遭臺北地檢署提起公訴。";
        var page = Page(Judged(PageTier.Key, new PageParty("鼎盛資產管理公司", PagePartyKind.Firm))) with
        {
            Text = text,
            Persons = PageReadings.Read(PageId, text, null, []).Persons,
            PublishedOn = new PartialDate(2026, 11, 20),
            PublishedOnSource = PublicationSource.Metadata,
        };
        var input = Input(page, Company());
        var analysis = CaseAnalyzer.Analyze(input, AsOf);
        var hit = Assert.Single(analysis.Hits);
        Assert.DoesNotContain(hit.Identity.Evidence.Keys, g => g is EvidenceGroup.StatedAge or EvidenceGroup.StatedBirthDate or EvidenceGroup.StatedGender or EvidenceGroup.TemporalRole);

        var e = Assert.Single(ExplanationBuilder.Build(input, analysis, asOf: AsOf).Hits);
        var json = System.Text.Json.JsonSerializer.Serialize(e, CaseJson.Options);
        Assert.DoesNotContain("45 歲", json, StringComparison.Ordinal);
        Assert.DoesNotContain("45歲", json, StringComparison.Ordinal);
        Assert.DoesNotContain("年齡 45", json, StringComparison.Ordinal);
        Assert.DoesNotContain("1980", json, StringComparison.Ordinal);
        Assert.All(e.Comparison.Skip(2), r => Assert.Equal((ComparisonStatus.ProfileMissing, (string?)null, (string?)"網頁只列公司名稱，沒有此欄位，網頁的公司不讀取此欄位"),
            (r.Status, r.ProfileValue, r.Note)));
        Assert.Equal("網頁只列公司名稱，沒有識別碼或其他欄位；除名稱外，沒有任何佐證。", e.Summary.KeyEvidenceOrGaps);
        var agreeing = e.Summary.AgreementsAndDifferences.Split('；')[0];
        Assert.Equal("相符：中文姓名", agreeing);
    }

    // One firm, one hit a page: the best agreement is the candidate, every other agreeing party the same as it, its names on the Profile.
    [Fact]
    public void Several_forms_of_the_subject_s_firm_on_one_page_are_one_hit()
    {
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["鼎盛資產管理股份有限公司", "Dingsheng Asset Management Co., Ltd."], null, null, ["TW"], null, null, null, null, [], [],
            PartyType: "法人");
        var judgment = Judged(PageTier.Key, new PageParty("鼎盛資產管理公司", PagePartyKind.Firm), new PageParty("鼎盛資產管理股份有限公司", PagePartyKind.Firm),
            new PageParty("Dingsheng Asset Management Ltd", PagePartyKind.Firm));
        var analysis = CaseAnalyzer.Analyze(Input(Page(judgment), subject), AsOf);

        Assert.Equal(
            [(Key(1), OrganisationNameLevel.Stem, (int?)6, false, (string?)Key(2)),
             (Key(2), OrganisationNameLevel.Full, null, true, null),
             (Key(3), OrganisationNameLevel.Stem, 24, false, Key(2))],
            Assert.Single(analysis.Pages!).Firms!.Select(f => (f.ProfileKey, f.NameStatus, f.StemLength, f.Candidate, f.SameAs)));
        var hit = Assert.Single(analysis.Hits);
        Assert.Equal((Key(2), "鼎盛資產管理公司|鼎盛資產管理股份有限公司|Dingsheng Asset Management Ltd", EvidenceDetails.OrgNameFull),
            (hit.Profile.ProfileKey, string.Join("|", hit.Profile.Names), hit.Identity.Evidence[EvidenceGroup.Name].Detail));

        // Without the full name: of two stems the longer is the candidate, though listed later.
        var stems = Judged(PageTier.Key, new PageParty("鼎盛資產管理公司", PagePartyKind.Firm), new PageParty("Dingsheng Asset Management Ltd", PagePartyKind.Firm));
        Assert.Equal(
            [(Key(1), OrganisationNameLevel.Stem, (int?)6, false, (string?)Key(2)),
             (Key(2), OrganisationNameLevel.Stem, 24, true, null)],
            Assert.Single(CaseAnalyzer.Analyze(Input(Page(stems), subject), AsOf).Pages!).Firms!.Select(f => (f.ProfileKey, f.NameStatus, f.StemLength, f.Candidate, f.SameAs)));
    }

    [Fact]
    public void Two_different_firms_on_one_page_of_which_one_agrees_are_one_hit_and_no_row_is_the_same_as_another()
    {
        var judgment = Judged(PageTier.Key, new PageParty("宏遠投資股份有限公司", PagePartyKind.Firm), new PageParty("鼎盛資產管理公司", PagePartyKind.Firm));
        var analysis = CaseAnalyzer.Analyze(Input(Page(judgment), Company()), AsOf);

        Assert.Equal([(Key(1), false, (string?)null), (Key(2), true, null)], Assert.Single(analysis.Pages!).Firms!.Select(f => (f.ProfileKey, f.Candidate, f.SameAs)));
        Assert.Equal([Key(2)], analysis.Hits.Select(h => h.Profile.ProfileKey));
    }

    // The identity decision of a legal person against a page firm: REVIEW whatever the name says, ENTITY_NAME_AGREEMENT (as
    // for a list organisation record) when the name agrees; NORMAL for a full name or a stem of four characters or more, LOW
    // for a shorter stem; different names are CONFLICT on the NAME evidence and never NO_MATCH. Never another decision.
    [Theory]
    [InlineData("鼎盛資產管理股份有限公司", "鼎盛資產管理股份有限公司", "EXACT", "ORG_NAME_FULL", "ENTITY_NAME_AGREEMENT", Stage3Rows.PartialSupport, "Normal")]
    [InlineData("鼎盛資產管理股份有限公司", "鼎盛資產管理公司", "PARTIAL", "ORG_NAME_STEM", "ENTITY_NAME_AGREEMENT", Stage3Rows.PartialSupport, "Normal")]
    [InlineData("鼎盛華興股份有限公司", "鼎盛華興公司", "PARTIAL", "ORG_NAME_STEM", "ENTITY_NAME_AGREEMENT", Stage3Rows.PartialSupport, "Normal")]
    [InlineData("鼎盛華股份有限公司", "鼎盛華公司", "PARTIAL", "ORG_NAME_STEM_SHORT", "ENTITY_NAME_AGREEMENT", null, "Low")]
    [InlineData("鼎盛股份有限公司", "鼎盛公司", "PARTIAL", "ORG_NAME_STEM_SHORT", "ENTITY_NAME_AGREEMENT", null, "Low")]
    [InlineData("鼎盛資產管理股份有限公司", "宏遠投資股份有限公司", "CONFLICT", null, "NON_PERSON_SUBJECT_REVIEW", null, "Low")]
    // A masked form beside a named one (forms split by |): the side is named, the name agrees.
    [InlineData("鼎盛資產管理股份有限公司|○○○○", "鼎盛資產管理股份有限公司", "EXACT", "ORG_NAME_FULL", "ENTITY_NAME_AGREEMENT", Stage3Rows.PartialSupport, "Normal")]
    [InlineData("鼎盛資產管理股份有限公司", "○○○○|鼎盛資產管理股份有限公司", "EXACT", "ORG_NAME_FULL", "ENTITY_NAME_AGREEMENT", Stage3Rows.PartialSupport, "Normal")]
    public void A_legal_person_against_a_page_firm_is_review_by_its_name_agreement(string subject, string firm, string status, string? detail, string reason,
        int? row, string priority)
    {
        var profile = PageCandidates.FirmProfile(Key(1), firm.Split('|'));
        // The subject holds a registration number (its tax field) and the page firm none: the identifier is PROFILE_MISSING.
        var identity = IdentityDecisionPolicy.Decide(Company() with { Names = subject.Split('|'), TaxId = new FieldValue("53917462", ValueState.Present) }, profile, [], AsOf);
        var pair = AssessmentPolicy.Assess(SourceConditions.FromPageJudgment(Judged(PageTier.Key)), identity);

        Assert.Equal((IdentityDecision.Review, reason, row, (string?)null, status, detail, Enum.Parse<ReviewPriority>(priority), (double?)null),
            (identity.Decision, Assert.Single(identity.ReasonCodes), identity.Stage3Row, identity.HardConflict,
             EnumCodes.Code(identity.Evidence[EvidenceGroup.Name].Status), identity.Evidence[EvidenceGroup.Name].Detail, pair.Priority!.Value, identity.MatchWeight?.Total));
        Assert.Equal(ComparisonStatus.ProfileMissing, identity.Evidence[EvidenceGroup.EntityIdentifier].Status);
    }

    [Fact]
    public void A_natural_person_against_a_page_firm_record_is_the_generic_non_person_review_compared_by_person_names()
    {
        var profile = PageCandidates.FirmProfile(Key(1), ["王大明"]);
        var identity = IdentityDecisionPolicy.Decide(Person(), profile, [], AsOf);
        Assert.Equal((IdentityDecision.Review, ReasonCodes.NonPersonSubjectReview, ComparisonStatus.Exact, (string?)null, (double?)null),
            (identity.Decision, Assert.Single(identity.ReasonCodes), identity.Evidence[EvidenceGroup.Name].Status, identity.Evidence[EvidenceGroup.Name].Detail, identity.MatchWeight?.Total));
    }

    // The firm's condition from the page judgment: NOT_NEGATIVE is NOT_HIT (a guard: such a page has no parties by the
    // judgment's rules); any other tier UNKNOWN. Never HIT.
    [Theory]
    [InlineData(PageTier.NotNegative, ConditionStatus.NotHit, "PAGE_JUDGED_NOT_NEGATIVE")]
    [InlineData(PageTier.Key, ConditionStatus.Unknown, "PAGE_FIRM_STAGE_NOT_READ")]
    [InlineData(PageTier.Reference, ConditionStatus.Unknown, "PAGE_FIRM_STAGE_NOT_READ")]
    [InlineData(PageTier.Counted, ConditionStatus.Unknown, "PAGE_FIRM_STAGE_NOT_READ")]
    public void A_page_firm_s_condition_is_a_fixed_rule_of_the_page_s_tier(PageTier tier, ConditionStatus status, string code)
    {
        var c = Assert.Single(SourceConditions.FromPageJudgment(Judged(tier, new PageParty("鼎盛資產管理公司", PagePartyKind.Firm))));
        Assert.Equal((ListType.AdverseMedia, status, ConditionBasis.PageJudgment, LegalStage.Unknown, (AmlRelevance?)null, code),
            (c.Type, c.Status, c.Basis, c.LegalStage, c.AmlRelevance, Assert.Single(c.ReasonCodes)));
    }

    // Through the analysis, a hand-built NOT_NEGATIVE judgment that names a firm (which the judgment never gives) is NOT_APPLICABLE.
    [Fact]
    public void A_page_firm_on_a_page_judged_not_negative_raises_no_condition()
    {
        var hit = Assert.Single(CaseAnalyzer.Analyze(Input(Page(Judged(PageTier.NotNegative, new PageParty("鼎盛資產管理公司", PagePartyKind.Firm))), Company()), AsOf).Hits);
        Assert.Equal((ConditionStatus.NotHit, ScreeningAssessment.NotApplicable, (ReviewPriority?)null), (hit.Conditions[0].Status, hit.PairResult, hit.ReviewPriority));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("unanswered")]
    public void A_page_not_judged_or_unanswered_gives_a_legal_person_no_firms(string judgment)
    {
        var page = Page(judgment == "none" ? null : new PageJudgment(PageJudgmentStatus.Unanswered, null, false, null, [], "test:0123456789ab"));
        var analysis = CaseAnalyzer.Analyze(Input(page, Company()), AsOf);
        Assert.Null(Assert.Single(analysis.Pages!).Firms);
        Assert.Empty(analysis.Hits);
    }

    // Only FIRM parties are screened: a judgment naming persons and products alone, one of them written as the company's
    // own name, adds no firm and no hit; the page's persons are screened as before.
    [Fact]
    public void A_judgment_naming_only_persons_and_products_gives_a_legal_person_no_firm_hit()
    {
        var judgment = Judged(PageTier.Key, new PageParty("王大明", PagePartyKind.Person), new PageParty("鼎盛資產管理公司", PagePartyKind.Person),
            new PageParty("鼎盛保本基金", PagePartyKind.Product));
        var analysis = CaseAnalyzer.Analyze(Input(Page(judgment), Company()), AsOf);

        var page = Assert.Single(analysis.Pages!);
        Assert.Empty(page.Firms!);
        Assert.All(page.Persons, p => Assert.False(p.Candidate));
        Assert.Empty(analysis.Hits);
    }

    // For a natural-person subject nothing changes: no firm row, and the analysis and explanation are those of a judgment without firms.
    [Fact]
    public void A_natural_person_s_analysis_is_the_same_with_firm_parties_and_without()
    {
        var withFirms = Input(Page(Judged(PageTier.Key, Parties)), Person());
        var withoutFirms = Input(Page(Judged(PageTier.Key, new PageParty("王大明", PagePartyKind.Person))), Person());
        var (a, b) = (CaseAnalyzer.Analyze(withFirms, AsOf), CaseAnalyzer.Analyze(withoutFirms, AsOf));

        Assert.Null(Assert.Single(a.Pages!).Firms);
        Assert.Equal([$"WEB:{PageId}-1"], a.Hits.Select(h => h.Profile.ProfileKey));
        static string Json(object o) => System.Text.Json.JsonSerializer.Serialize(o, CaseJson.Options);
        Assert.Equal(Json(b), Json(a with { Pages = b.Pages }));
        Assert.Equal(Json(ExplanationBuilder.Build(withoutFirms, b)), Json(ExplanationBuilder.Build(withFirms, a)));
        // No reading is asked for a firm, with or without a legal-person subject.
        Assert.Equal(CaseAnalyzer.NewsReadingRequests(withoutFirms).Select(r => r.ReadingKey), CaseAnalyzer.NewsReadingRequests(Input(withFirms.Pages![0], Company())).Select(r => r.ReadingKey));
    }

    [Fact]
    public void A_firm_key_and_a_person_key_of_the_same_page_never_collide()
    {
        Assert.Equal($"WEB:{PageId}-F1", ProfileKeys.PageFirmKey(PageId, 1));
        Assert.NotEqual(PageReadings.PersonKey(PageId, 1), ProfileKeys.PageFirmKey(PageId, 1));
        Assert.Equal((true, true, false, false, false), (ProfileKeys.IsPageFirm(ProfileKeys.PageFirmKey(PageId, 12)), ProfileKeys.IsWeb(ProfileKeys.PageFirmKey(PageId, 1)),
            ProfileKeys.IsPageFirm(PageReadings.PersonKey(PageId, 1)), ProfileKeys.IsPageFirm(PageReadings.PersonKey("x-F1", 2)), ProfileKeys.IsPageFirm("DJ:1-F1")));
        Assert.Equal($"{PageId}-F1", ProfileKeys.IdOf(ProfileKeys.PageFirmKey(PageId, 1)));
    }

    [Fact]
    public void ProfileKeys_reads_back_the_key_a_page_person_was_written_with()
    {
        var key = PageReadings.PersonKey(PageId, 3);
        Assert.Equal(($"WEB:{PageId}-3", true, $"{PageId}-3", key),
            (key, ProfileKeys.IsWeb(key), ProfileKeys.IdOf(key), ProfileKeys.KeyOf(key)));
    }
}
