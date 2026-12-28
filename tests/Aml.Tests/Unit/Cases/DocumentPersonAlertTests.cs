using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Report;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Tests.Unit.Cases.NamedOnDocument;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(DocumentCandidates))]
public class DocumentPersonAlertTests
{
    private static readonly DocumentId DocumentId = Id;

    [Theory]
    [InlineData("（男，民國69年5月20日生）", "REVIEW", 5, "PARTIAL_SUPPORT_ONLY", "NEWS_BIRTH_DATE_AGREES", "REVIEW")]
    [InlineData("（男，民國70年5月20日生）", "REVIEW", 6, "NO_NON_PREREQUISITE_SUPPORT", "STATED_BIRTH_DATE_WITHIN_TOLERANCE", "REVIEW")]
    [InlineData("（男，民國73年5月20日生）", "NO_MATCH", null, "STATED_DOB_CONFLICT", "NEWS_BIRTH_DATE_DIFFERENCE", "NO_HIT")]
    [InlineData("（女）", "REVIEW", 6, "NO_NON_PREREQUISITE_SUPPORT", "NEWS_GENDER_DIFFERENCE", "REVIEW")]
    [InlineData("", "REVIEW", 6, "NO_NON_PREREQUISITE_SUPPORT", null, "REVIEW")]
    public void A_document_person_named_as_the_customer_is_compared_as_attached_news_is(string stated, string decision, int? row, string reason, string? statedCode, string result)
    {
        var document = Document($"〔本報記者／臺北報導〕被告王大明{stated}涉嫌詐欺，遭臺北地檢署提起公訴。\n證人李小華到庭。");

        var a = CaseAnalyzer.Analyze(Input(document), asOf: new DateOnly(2026, 11, 27));

        var alert = Assert.Single(a.Alerts);
        Assert.Equal(($"WEB:{DocumentId}-1", 0, decision, row, reason), (alert.Profile.ProfileKey.ToString(), alert.CandidateRows, EnumCodes.Code(alert.Identity.Decision), alert.Identity.Stage3Row, alert.Identity.ReasonCodes[0]));
        Assert.Equal(("EXACT", "PROFILE_MISSING", "PROFILE_MISSING"), (EnumCodes.Code(alert.Identity.Evidence[EvidenceGroup.Name].Status),
            EnumCodes.Code(alert.Identity.Evidence[EvidenceGroup.Gender].Status), EnumCodes.Code(alert.Identity.Evidence[EvidenceGroup.Nationality].Status)));
        Assert.Equal(statedCode, alert.Identity.Evidence.Values.FirstOrDefault(e => e.Group is EvidenceGroup.StatedBirthDate or EvidenceGroup.StatedGender)?.Detail);
        var c = Assert.Single(alert.Conditions);
        Assert.Equal((ListType.AdverseMedia, ConditionStatus.Hit, LegalStage.Indicted, result), (c.Type, c.Status, c.LegalStage, EnumCodes.Code(alert.PairResult)));
        Assert.Equal([("王大明", true), ("李小華", false)], Assert.Single(a.Documents!).Persons.Select(p => (p.Name, p.Candidate)));
        CodeCatalogAssert.AssertKnown(Input(document), a);
    }

    [Fact]
    public void A_document_person_s_evidence_score_counts_its_record_at_the_news_factor()
    {
        var input = Input(Document("〔本報記者／臺北報導〕被告王大明（男，民國69年5月20日生）涉嫌詐欺，遭臺北地檢署提起公訴。"));
        var score = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27))).Alerts).EvidenceScore!;

        var name = Assert.Single(score.Identity.Items, i => i.Of == "NAME");
        Assert.Equal((Aml.Core.Cases.Scoring.SourceKind.AllowlistedNews, 0.6m), (name.Source, name.Reliability));
        Assert.Equal(9.0m, Assert.Single(score.Identity.Items, i => i.Of == "STATED_BIRTH_DATE").Points);
        Assert.Equal(("INDICTED", 48m), (Assert.Single(Assert.Single(score.Conditions).Items).Of, score.Conditions[0].Total));
    }

    [Theory]
    [InlineData(PageCategory.Crime, PageTier.Key)]
    [InlineData(PageCategory.None, PageTier.NotNegative)]
    public void A_page_assessment_is_shown_on_the_case_s_pages_and_changes_nothing_else(PageCategory category, PageTier tier)
    {
        var document = Document("〔本報記者／臺北報導〕被告王大明（男，民國69年5月20日生）涉嫌詐欺，遭臺北地檢署提起公訴。");
        var assessment = new PageAssessment(PageAssessmentStatus.Assessed, category, false, tier,
            category == PageCategory.None ? [] : [new PageParty("王大明", PagePartyKind.Person)], "test:0123456789ab");
        var asOf = new DateOnly(2026, 11, 27);
        var plain = CaseAnalyzer.Analyze(Input(document), asOf);
        var assessedInput = Input(document with { PageAssessment = assessment });
        var assessed = CaseAnalyzer.Analyze(assessedInput, asOf);

        Assert.Same(assessment, Assert.Single(assessed.Documents!).PageAssessment);
        Assert.Null(Assert.Single(plain.Documents!).PageAssessment);
        static string Json(object o) => System.Text.Json.JsonSerializer.Serialize(o, AmlJson.Options);
        Assert.Equal(Json(plain), Json(assessed with { Documents = plain.Documents }));
        Assert.Equal(Json(ExplanationBuilder.Build(Input(document), plain)), Json(ExplanationBuilder.Build(assessedInput, assessed)));
    }

    [Theory]
    [InlineData("44", "2026-11-20", "AGE_COMPATIBLE_AT_REPORT", IdentityDecision.Review)]
    [InlineData("43", "2026-11-20", "AGE_DIFFERENCE_AT_REPORT", IdentityDecision.NoMatch)]
    [InlineData("60", null, "AGE_NOT_COMPARABLE", IdentityDecision.Review)]
    public void A_stated_age_on_a_document_is_compared_at_its_publication_date_exactly_as_attached_news_at_its_report_date(string age, string? publishedOn, string code,
        IdentityDecision decision)
    {
        var text = $"〔本報記者／臺北報導〕被告王大明（{age}歲）涉嫌詐欺，遭臺北地檢署提起公訴。";
        var on = PartialDate.Parse(publishedOn);
        var document = Document(text) with { PublishedOn = on, PublishedOnSource = on is null ? PublicationSource.Missing : PublicationSource.Metadata };

        var alert = Assert.Single(CaseAnalyzer.Analyze(Input(document), asOf: new DateOnly(2026, 11, 27)).Alerts);

        Assert.Equal(int.Parse(age, System.Globalization.CultureInfo.InvariantCulture), document.Persons![0].StatedAge);
        var evidence = alert.Identity.Evidence[EvidenceGroup.StatedAge];
        Assert.Equal(code, evidence.Detail);
        var attached = new NewsItem(null, "詐欺案起訴", "news.example.test", on, text);
        Assert.Equal(StatedAgeCheck.Check(Subject(), PairTexts.Items(Subject(), alert.Profile, [attached]))! with { Sources = null }, evidence with { Sources = null });
        Assert.Equal(DocumentId.ToString(), Assert.Single(evidence.Sources!));
        Assert.Equal(decision, alert.Identity.Decision);
        Assert.Equal(decision == IdentityDecision.NoMatch ? ReasonCodes.StatedDobConflict : null, alert.Identity.HardConflict);
        var asNews = IdentityDecisionPolicy.Decide(Subject(), alert.Profile with { ProfileKey = ProfileKey.Of("DJ:1") }, attached);
        Assert.Equal((decision, alert.Identity.HardConflict), (asNews.Decision, asNews.HardConflict));
    }

    [Fact]
    public void A_stated_age_on_a_document_dated_only_by_its_update_date_is_not_compared_and_the_date_is_shown_as_an_update()
    {
        var document = Document("〔本報記者／臺北報導〕被告王大明（60歲）涉嫌詐欺，遭臺北地檢署提起公訴。") with
        {
            PublishedOn = new PartialDate(2026, 11, 20),
            PublishedOnSource = PublicationSource.UpdateDate,
        };
        var input = Input(document);
        var analysis = CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27));
        var alert = Assert.Single(analysis.Alerts);

        Assert.Equal(("AGE_NOT_COMPARABLE", IdentityDecision.Review, (string?)null),
            (alert.Identity.Evidence[EvidenceGroup.StatedAge].Detail, alert.Identity.Decision, alert.Identity.HardConflict));
        var news = DocumentCandidates.News(document);
        Assert.Equal(((PartialDate?)null, (PartialDate?)new PartialDate(2026, 11, 20)), (news.PublishedOn, news.UpdatedOn));
        var e = Assert.Single(ExplanationBuilder.Build(input, analysis).Alerts);
        Assert.Null(Assert.Single(e.Sources).PublishedOn);
        Assert.Contains("網頁未載發布日期，只載更新日期 2026-11-20（UPDATE_DATE），不作報導日期，所載年齡不比對", e.Summary.ExternalData, StringComparison.Ordinal);
    }

    [Fact]
    public void The_customer_named_on_a_document_as_the_victim_raises_no_condition_and_a_document_naming_only_others_adds_no_alert()
    {
        var victim = Document("〔本報記者／臺北報導〕林小華涉嫌以投資名義詐取款項，被害人王大明報案後，警方依詐欺罪嫌移送地檢署偵辦。");
        var alert = Assert.Single(CaseAnalyzer.Analyze(Input(victim), asOf: new DateOnly(2026, 11, 27)).Alerts);
        Assert.Equal((ConditionStatus.NotHit, ScreeningAssessment.NotApplicable, (ReviewPriority?)null), (alert.Conditions[0].Status, alert.PairResult, alert.ReviewPriority));
        Assert.Contains(SourceConditions.DocumentPersonNotSuspect, alert.Conditions[0].ReasonCodes);

        var others = Document("〔本報記者／臺北報導〕林小華涉嫌詐欺，遭臺北地檢署提起公訴。");
        var a = CaseAnalyzer.Analyze(Input(others), asOf: new DateOnly(2026, 11, 27));
        Assert.Empty(a.Alerts);
        Assert.Equal(ScreeningAssessment.NoHit, a.CaseResult());
        Assert.Equal([("林小華", false)], Assert.Single(a.Documents!).Persons.Select(p => (p.Name, p.Candidate)));
    }

    [Theory]
    [InlineData("〔本報記者／臺北報導〕林小華涉嫌詐欺，遭臺北地檢署提起公訴。證人王大明出庭作證。", ConditionStatus.Unknown, LegalStage.Unknown, "DOCUMENT_STAGE_NOT_READ")]
    [InlineData("〔本報記者／臺北報導〕林小華涉嫌詐欺，遭臺北地檢署提起公訴，證人王大明出庭作證。", ConditionStatus.Hit, LegalStage.Indicted, "")]
    [InlineData("前法官王大明因收賄遭判處有期徒刑10年。", ConditionStatus.Hit, LegalStage.Convicted, "")]
    [InlineData("律師王大明因詐欺遭判處有期徒刑10年。", ConditionStatus.Unknown, LegalStage.Convicted, "DOCUMENT_ROLE_AGAINST_CONVICTION")]
    public void The_customer_named_on_a_document_as_a_witness_a_former_official_or_a_convicted_one_is_not_concluded_no_suspect(string text, ConditionStatus status, LegalStage stage, string codes)
    {
        var alert = Assert.Single(CaseAnalyzer.Analyze(Input(Document(text)), asOf: new DateOnly(2026, 11, 27)).Alerts);

        var c = Assert.Single(alert.Conditions);
        Assert.Equal((status, stage, codes, ScreeningAssessment.Review), (c.Status, c.LegalStage, string.Join(",", c.ReasonCodes), alert.PairResult));
    }

    [Theory]
    [InlineData(true, "v1", "")]
    [InlineData(true, null, "，讀出此人的模型版本已停用或不同，請以原文為準")]
    [InlineData(false, null, "，無法確認讀出此人的模型版本是否為目前版本")]
    public void A_person_only_the_models_read_is_shown_with_the_standing_of_the_version_that_read_the_page(bool knownHere, string? version, string said)
    {
        var document = Document("被告李小華涉嫌詐欺。\n同案的王大明亦遭約談。");
        var reader = new FakeNewsModel(new Dictionary<string, string> { ["王大明"] = "PER-Suspect" }) { Version = "v1" };
        var reading = DocumentReadings.Read(new(DocumentId, document.Text!), reader);
        var input = Input(document with { Persons = reading.Persons, Model = reading.Model });
        var analysed = new AnalysedCase(input, CaseAnalyzer.Analyze(input, TestDates.AsOf), TestDates.AsOf, IdentityRules.Default, new(knownHere, version));

        var explanation = ExplanationBuilder.Build(analysed, CaseNews.Digests(input, analysed.Analysis));

        Assert.EndsWith($"；此人由新聞模型讀出（MODEL_READ）{said}。", Assert.Single(explanation.Alerts).Summary.ExternalData, StringComparison.Ordinal);
        var page = Assert.Single(CaseReport.Of(ReportedCase.Record(), CaseRevisions.First(analysed.Analysis, explanation)).Candidates);
        Assert.Equal($"網頁 1 筆（news.example.test：詐欺案起訴）；此人由新聞模型讀出{said}；已比對 1 份網頁或裁判書所載的人物或公司。", page.Said("P34"));
    }

    [Fact]
    public void A_document_alert_is_explained_with_the_document_as_its_cited_source()
    {
        var input = Input(Document("〔本報記者／臺北報導〕被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。"));
        var e = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27))).Alerts);

        var source = Assert.Single(e.Sources);
        Assert.Equal(("S1", DocumentId.ToString(), "news.example.test：詐欺案起訴", Url, "2026-11-20", SourceUse.LegalStage), (source.Ref, source.Id, source.Name, source.Url, source.RetrievedOn, source.UsedFor));
        Assert.Equal(($"WEB:{DocumentId}-1", true), (e.ProfileKey.ToString(), e.AttachedNews));
        Assert.StartsWith($"收到網頁的人物 WEB:{DocumentId}-1[S1]判定為 ", e.Summary.ExternalData, StringComparison.Ordinal);
        Assert.Equal("王大明", Assert.Single(Assert.Single(e.NewsDigests).People).Name);
    }
}
