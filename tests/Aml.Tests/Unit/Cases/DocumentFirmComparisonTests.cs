using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Tests.Unit.Cases.FirmOnDocument;
using static Aml.Tests.Unit.Cases.NamedOnDocument;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(DocumentCandidates))]
public class DocumentFirmComparisonTests
{
    private static readonly DocumentId DocumentId = Id;

    private static ScreenedSubject Person() => Subject();

    [Fact]
    public void The_explanation_of_a_document_firm_names_it_as_a_firm_with_the_document_s_category_and_tier_and_compares_names_as_organisations()
    {
        var input = Input(Document(Judged(PageTier.Key, Parties)), Company());
        var analysis = CaseAnalyzer.Analyze(input, AsOf);
        var e = ExplanationBuilder.Build(input, analysis, asOf: AsOf).Alerts[0];

        Assert.StartsWith($"收到網頁的公司 {Key(1)}[S1]由網頁判斷的模型列為負面事件的當事人（網頁類別 CRIME，層級 KEY），判定為 ADVERSE_MEDIA（條件狀態 UNKNOWN，",
            e.Summary.ExternalData, StringComparison.Ordinal);
        Assert.EndsWith("；網頁沒有此公司的識別碼或其他欄位，只比對名稱；模型列出的當事人只是候選，不是此事件屬於此公司的證據。", e.Summary.ExternalData, StringComparison.Ordinal);
        Assert.DoesNotContain("性別", e.Summary.ExternalData, StringComparison.Ordinal);
        var name = Assert.Single(e.Comparison, r => r.Field == "中文姓名");
        Assert.Equal((ComparisonStatus.Partial, EvidenceDetails.OrgNameStem), (name.Status, name.Difference));
        Assert.True(e.NewsDigest is { People.Count: 0, Events.Count: 0 });
        var score = e.EvidenceScore!;
        Assert.Equal((0m, true), (score.Identity.Total, score.Identity.Applied.Contains("SCORE_CAPPED_ENTITY_RECORD")));
        Assert.Equal((0m, "SCORE_CONDITION_STAGE_UNKNOWN"), (score.Conditions[0].Total, Assert.Single(score.Conditions[0].Applied)));
    }

    private static DocumentRecord FirmWithAnAgeAndABirthDate()
    {
        const string text = "〔本報記者／臺北報導〕鼎盛資產管理公司（45歲，1980年5月3日生）涉嫌違法吸金，遭臺北地檢署提起公訴。";
        return Document(Judged(PageTier.Key, new PageParty("鼎盛資產管理公司", PagePartyKind.Firm))) with
        {
            Text = text,
            Persons = DocumentReadings.Read(new(DocumentId, text), null, []).Persons,
            PublishedOn = new PartialDate(2026, 11, 20),
            PublishedOnSource = PublicationSource.Metadata,
        };
    }

    [Fact]
    public void A_document_firm_reads_no_stated_age_birth_date_or_gender_from_the_document_text()
    {
        var input = Input(FirmWithAnAgeAndABirthDate(), Company());
        var analysis = CaseAnalyzer.Analyze(input, AsOf);
        var alert = Assert.Single(analysis.Alerts);
        Assert.DoesNotContain(alert.Identity.Evidence.Keys, g => g is EvidenceGroup.StatedAge or EvidenceGroup.StatedBirthDate or EvidenceGroup.StatedGender or EvidenceGroup.TemporalRole);

        var e = Assert.Single(ExplanationBuilder.Build(input, analysis, asOf: AsOf).Alerts);
        var json = System.Text.Json.JsonSerializer.Serialize(e, AmlJson.Options);
        Assert.DoesNotContain("45 歲", json, StringComparison.Ordinal);
        Assert.DoesNotContain("45歲", json, StringComparison.Ordinal);
        Assert.DoesNotContain("年齡 45", json, StringComparison.Ordinal);
        Assert.DoesNotContain("1980", json, StringComparison.Ordinal);
        Assert.All(e.Comparison.Skip(2), r => Assert.Equal((ComparisonStatus.ProfileMissing, (string?)null, (string?)"來源文件只列公司名稱，沒有此欄位，文件所列公司不讀取此欄位"),
            (r.Status, r.ProfileValue, r.Note)));
        Assert.Equal("來源文件只列公司名稱，沒有識別碼或其他欄位；除名稱外，沒有任何佐證。", e.Summary.KeyEvidenceOrGaps);
        var agreeing = e.Summary.AgreementsAndDifferences.Split('；')[0];
        Assert.Equal("相符：中文姓名", agreeing);
    }

    [Theory]
    [InlineData("鼎盛資產管理股份有限公司", "鼎盛資產管理股份有限公司", "EXACT", "ORG_NAME_FULL", "ENTITY_NAME_AGREEMENT", Stage3Rows.PartialSupport, "Normal")]
    [InlineData("鼎盛華興股份有限公司", "鼎盛華興公司", "PARTIAL", "ORG_NAME_STEM", "ENTITY_NAME_AGREEMENT", Stage3Rows.PartialSupport, "Normal")]
    [InlineData("鼎盛華股份有限公司", "鼎盛華公司", "PARTIAL", "ORG_NAME_STEM_SHORT", "ENTITY_NAME_AGREEMENT", null, "Low")]
    [InlineData("鼎盛資產管理股份有限公司", "宏遠投資股份有限公司", "CONFLICT", null, "NON_PERSON_SUBJECT_REVIEW", null, "Low")]
    [InlineData("鼎盛資產管理股份有限公司|○○○○", "鼎盛資產管理股份有限公司", "EXACT", "ORG_NAME_FULL", "ENTITY_NAME_AGREEMENT", Stage3Rows.PartialSupport, "Normal")]
    [InlineData("鼎盛資產管理股份有限公司", "○○○○|鼎盛資產管理股份有限公司", "EXACT", "ORG_NAME_FULL", "ENTITY_NAME_AGREEMENT", Stage3Rows.PartialSupport, "Normal")]
    public void A_legal_person_against_a_document_firm_is_review_by_its_name_agreement(string subject, string firm, string status, string? detail, string reason,
        int? row, string priority)
    {
        var profile = DocumentCandidates.FirmProfile(Key(1), firm.Split('|'));
        var identity = IdentityDecisionPolicy.Decide(Company() with { Names = subject.Split('|'), TaxId = new FieldValue("53917462", ValueState.Present) }, profile, [], AsOf);
        var pair = AssessmentPolicy.Assess(SourceConditions.FromPageJudgment(Judged(PageTier.Key)), identity);

        Assert.Equal((IdentityDecision.Review, reason, row, (string?)null, status, detail, Enum.Parse<ReviewPriority>(priority), (double?)null),
            (identity.Decision, Assert.Single(identity.ReasonCodes), identity.Stage3Row, identity.HardConflict,
             EnumCodes.Code(identity.Evidence[EvidenceGroup.Name].Status), identity.Evidence[EvidenceGroup.Name].Detail, pair.Priority!.Value, identity.MatchWeight?.Total));
        Assert.Equal(ComparisonStatus.ProfileMissing, identity.Evidence[EvidenceGroup.EntityIdentifier].Status);
    }

    [Fact]
    public void A_natural_person_against_a_document_firm_record_is_the_generic_non_person_review_compared_by_person_names()
    {
        var profile = DocumentCandidates.FirmProfile(Key(1), ["王大明"]);
        var identity = IdentityDecisionPolicy.Decide(Person(), profile, [], AsOf);
        Assert.Equal((IdentityDecision.Review, ReasonCodes.NonPersonSubjectReview, ComparisonStatus.Exact, (string?)null, (double?)null),
            (identity.Decision, Assert.Single(identity.ReasonCodes), identity.Evidence[EvidenceGroup.Name].Status, identity.Evidence[EvidenceGroup.Name].Detail, identity.MatchWeight?.Total));
    }

    [Fact]
    public void A_natural_person_s_analysis_is_the_same_with_firm_parties_and_without()
    {
        var withFirms = Input(Document(Judged(PageTier.Key, Parties)), Person());
        var withoutFirms = Input(Document(Judged(PageTier.Key, new PageParty("王大明", PagePartyKind.Person))), Person());
        var (a, b) = (CaseAnalyzer.Analyze(withFirms, AsOf), CaseAnalyzer.Analyze(withoutFirms, AsOf));

        Assert.Null(Assert.Single(a.Documents!).Firms);
        Assert.Equal([$"WEB:{DocumentId}-1"], a.Alerts.Select(h => h.Profile.ProfileKey.ToString()));
        static string Json(object o) => System.Text.Json.JsonSerializer.Serialize(o, AmlJson.Options);
        Assert.Equal(Json(b), Json(a with { Documents = b.Documents }));
        Assert.Equal(Json(ExplanationBuilder.Build(withoutFirms, b)), Json(ExplanationBuilder.Build(withFirms, a)));
        Assert.Equal(CaseAnalyzer.NewsReadingRequests(withoutFirms).Select(r => r.ReadingKey), CaseAnalyzer.NewsReadingRequests(Input(withFirms.Documents![0], Company())).Select(r => r.ReadingKey));
    }
}
