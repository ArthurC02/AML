using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(DocumentCandidates))]
public class DocumentCandidateTests
{
    private static readonly DocumentId DocumentId = DocumentId.Parse("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
    private const string Url = "https://news.example.test/a/1";

    private static ScreenedSubject Subject(string name = "王大明") =>
        new(SubjectRole.Customer, null, [name], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);

    private static DocumentPerson Person(string name, string[] forms, NewsParty? party = null, LegalStage stage = LegalStage.Alleged,
        PersonReadBy readBy = PersonReadBy.RuleRead, string[]? stageCodes = null) =>
        new(ProfileKey.Of($"WEB:{DocumentId}-1"), name, forms, [], party, [], [], null, [], null, stage, stage == LegalStage.Unknown ? null : StageBasis.Keyword, null,
            stageCodes ?? [], [], readBy);

    private static DocumentRecord Document(string text) =>
        new(DocumentId, Url, DocumentStatus.Read, new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero), null, Url, "text/html", "詐欺案起訴",
            new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero), "C0FFEE", text, DocumentReadings.Read(DocumentId, text, null, []).Persons, []);

    private static CaseInput Input(DocumentRecord document, ScreenedSubject? subject = null) =>
        new(subject ?? Subject(), [], new Dictionary<ProfileId, SourceProfile>(), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), [], Documents: [document]);

    [Theory]
    [InlineData("王大明", "王大明|王男", "EXACT", null, true)]
    [InlineData("鍾大明", "鐘大明", "EXACT", "VARIANT_CHARACTERS", true)]
    [InlineData("王大明", "王大名", "PARTIAL", "NOT_IDENTICAL_AFTER_NORMALIZATION（Jaro-Winkler 0.82，Levenshtein 1，DISSIMILAR）", false)]
    [InlineData("王明", "王○明", "PROFILE_MISSING", "REDACTED_NAME", false)]
    public void A_document_person_is_a_candidate_only_when_a_written_name_is_exact_and_every_person_is_recorded(
        string subject, string forms, string status, string? detail, bool candidate)
    {
        var written = forms.Split('|');
        var document = Document("x") with { Persons = [Person(written[0], written)] };

        var person = Assert.Single(DocumentCandidates.Screen(Subject(subject), document).Persons);

        Assert.Equal(($"WEB:{DocumentId}-1", written[0], status, detail, RetrievalMode.SourcePage, candidate),
            (person.ProfileKey.ToString(), person.Name, EnumCodes.Code(person.NameStatus), person.NameDetail, person.Mode, person.Candidate));
    }

    [Fact]
    public void A_document_person_as_a_source_record_carries_its_unmasked_names_only_and_the_document_as_its_attached_text()
    {
        var document = Document("被告王大明涉嫌詐欺。") with { PublishedOn = new PartialDate(2026, 11, 19), PublishedOnSource = PublicationSource.Metadata };
        var person = Person("王大明", ["王男", "王大明", "王○明", "○大明", ""], readBy: PersonReadBy.ModelRead);

        var profile = DocumentCandidates.Profile(person);
        Assert.Equal(($"WEB:{DocumentId}-1", "王大明,王男", "Person", Findings.ModelRead),
            (profile.ProfileKey.ToString(), string.Join(",", profile.Names), profile.RecordType, string.Join(",", profile.Findings)));
        Assert.True(profile.Gender is null && profile.DatesOfBirth.Count == 0 && profile.Citizenship.Count == 0 && profile.Categories.Count == 0 && profile.Sources.Count == 0);
        Assert.Empty(DocumentCandidates.Profile(person with { ReadBy = PersonReadBy.RuleRead }).Findings);

        var news = DocumentCandidates.News(document, person);
        Assert.Equal(($"{DocumentId}-1", DocumentId.ToString(), "詐欺案起訴", "news.example.test", (PartialDate?)new PartialDate(2026, 11, 19), (PartialDate?)null, document.Text, Url, "2026-11-20"),
            (news.ProfileId.Value, news.ItemId, news.Title, news.Publisher, news.PublishedOn, news.UpdatedOn, news.Text, news.Url, news.RetrievedOn));
        var bare = DocumentCandidates.News(document with { Title = null, Text = null }, person);
        Assert.Equal(("", ""), (bare.Title, bare.Text));
        Assert.Equal(Findings.ModelRead, EnumCodes.Code(PersonReadBy.ModelRead));
    }

    [Fact]
    public void A_web_key_finds_the_document_that_holds_its_person_or_firm()
    {
        var otherId = DocumentId.Parse("fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210");
        var judged = new PageJudgment(PageJudgmentStatus.Judged, PageCategory.Crime, false, PageTier.Key, [new PageParty("鼎盛資產管理公司", PagePartyKind.Firm)], "test:0123456789ab");
        var firmDocument = Document("y") with { DocumentId = otherId, Persons = null, PageJudgment = judged };
        var personDocument = Document("x") with { Persons = [Person("王大明", ["王大明"])] };
        var input = Input(personDocument) with { Documents = [firmDocument, personDocument] };

        Assert.Same(personDocument, DocumentCandidates.Find(input, ProfileKey.Of($"WEB:{DocumentId}-1")));
        Assert.Same(firmDocument, DocumentCandidates.Find(input, ProfileKey.Of($"WEB:{otherId}-F1")));
        Assert.Null(DocumentCandidates.Find(input, ProfileKey.Of($"WEB:{otherId}-9")));
        Assert.Null(DocumentCandidates.Find(input with { Documents = null }, ProfileKey.Of($"WEB:{DocumentId}-1")));
        Assert.Empty(DocumentCandidates.Screen(Subject(), firmDocument).Persons);
    }

    [Fact]
    public void A_document_as_attached_text_is_its_reading_fold_and_the_stored_document_is_unchanged()
    {
        const string stored = "被告\U0000F9E1小明（Ａ１）涉嫌詐欺。";
        var document = Document(stored);
        var news = DocumentCandidates.News(document, Assert.Single(document.Persons!));
        Assert.Equal(("被告李小明（A1）涉嫌詐欺。", stored), (news.Text, document.Text));
    }

    [Theory]
    [InlineData(PersonReadBy.RuleRead, NewsParty.Victim, LegalStage.Alleged, "STAGE_SECOND_LOOK_CONFIRMED", "NOT_HIT", "STAGE_SECOND_LOOK_CONFIRMED,DOCUMENT_PERSON_NOT_SUSPECT")]
    [InlineData(PersonReadBy.RuleRead, NewsParty.Official, LegalStage.Convicted, "STAGE_SECOND_LOOK_CONFIRMED", "UNKNOWN", "STAGE_SECOND_LOOK_CONFIRMED,DOCUMENT_ROLE_AGAINST_CONVICTION")]
    [InlineData(PersonReadBy.ModelRead, NewsParty.Official, LegalStage.Convicted, "", "HIT", "")]
    [InlineData(PersonReadBy.ModelRead, NewsParty.Victim, LegalStage.Alleged, "", "HIT", "")]
    [InlineData(PersonReadBy.RuleRead, null, LegalStage.Unknown, "STAGE_READERS_DISAGREE", "UNKNOWN", "STAGE_READERS_DISAGREE")]
    public void A_document_person_s_condition_is_the_stage_the_document_reading_gave_and_a_role_word_the_rules_read_that_is_no_suspect_s_raises_none(
        PersonReadBy readBy, NewsParty? party, LegalStage stage, string stageCodes, string status, string codes)
    {
        var person = Person("王大明", ["王大明"], party, stage, readBy, stageCodes.Length == 0 ? [] : [stageCodes]);

        var c = Assert.Single(SourceConditions.FromDocument(person, DocumentCandidates.Profile(person), AmlRelevanceStated.Read("王大明涉嫌詐欺。", DocumentCandidates.Profile(person).Names)));

        Assert.Equal((ListType.AdverseMedia, status, ConditionBasis.DocumentReading, stage, person.StageBasis, codes),
            (c.Type, EnumCodes.Code(c.Status), c.Basis, c.LegalStage, c.LegalStageBasis, string.Join(",", c.ReasonCodes)));
    }

    private const string NotHit = "NOT_HIT DOCUMENT_PERSON_NOT_SUSPECT", Hit = "HIT ", NotRead = "UNKNOWN DOCUMENT_STAGE_NOT_READ", Against = "UNKNOWN DOCUMENT_ROLE_AGAINST_CONVICTION";

    [Theory]
    [InlineData(LegalStage.Unknown, NotRead, NotHit, NotRead, NotHit, NotRead)]
    [InlineData(LegalStage.Alleged, Hit, NotHit, Hit, NotHit, Hit)]
    [InlineData(LegalStage.Indicted, Hit, NotHit, Hit, NotHit, Hit)]
    [InlineData(LegalStage.Wanted, Hit, NotHit, Hit, NotHit, Hit)]
    [InlineData(LegalStage.Convicted, Hit, Against, Hit, Against, Hit)]
    [InlineData(LegalStage.Acquitted, Hit, NotHit, Hit, NotHit, Hit)]
    [InlineData(LegalStage.Dismissed, Hit, NotHit, Hit, NotHit, Hit)]
    public void A_victim_s_or_an_official_s_word_concludes_not_hit_at_every_stage_but_a_conviction(
        LegalStage stage, string suspect, string victim, string witness, string official, string noParty)
    {
        string Read(NewsParty? party)
        {
            var person = Person("張文華", ["張文華"], party, stage, PersonReadBy.RuleRead, []);
            var profile = DocumentCandidates.Profile(person);
            var c = Assert.Single(SourceConditions.FromDocument(person, profile, AmlRelevanceStated.Read("張文華出席。", profile.Names)));
            return $"{EnumCodes.Code(c.Status)} {string.Join(",", c.ReasonCodes)}";
        }
        Assert.Equal([suspect, victim, witness, official, noParty],
            new[] { Read(NewsParty.Suspect), Read(NewsParty.Victim), Read(NewsParty.Witness), Read(NewsParty.Official), Read(null) });
    }

    [Theory]
    [InlineData("（男，民國69年5月20日生）", "REVIEW", 5, "PARTIAL_SUPPORT_ONLY", "NEWS_BIRTH_DATE_AGREES", "REVIEW")]
    [InlineData("（男，民國70年5月20日生）", "REVIEW", 6, "NO_NON_PREREQUISITE_SUPPORT", "DOCUMENT_BIRTH_DATE_WITHIN_TOLERANCE", "REVIEW")]
    [InlineData("（男，民國73年5月20日生）", "NO_MATCH", null, "STATED_DOB_CONFLICT", "NEWS_BIRTH_DATE_DIFFERENCE", "NO_HIT")]
    [InlineData("（女）", "REVIEW", 6, "NO_NON_PREREQUISITE_SUPPORT", "NEWS_GENDER_DIFFERENCE", "REVIEW")]
    [InlineData("", "REVIEW", 6, "NO_NON_PREREQUISITE_SUPPORT", null, "REVIEW")]
    public void A_document_person_named_as_the_customer_is_compared_as_attached_news_is(string stated, string decision, int? row, string reason, string? statedCode, string result)
    {
        var document = Document($"〔本報記者／臺北報導〕被告王大明{stated}涉嫌詐欺，遭臺北地檢署提起公訴。\n證人李小華到庭。");

        var a = CaseAnalyzer.Analyze(Input(document), asOf: new DateOnly(2026, 11, 27));

        var hit = Assert.Single(a.Hits);
        Assert.Equal(($"WEB:{DocumentId}-1", 0, decision, row, reason), (hit.Profile.ProfileKey.ToString(), hit.CandidateRows, EnumCodes.Code(hit.Identity.Decision), hit.Identity.Stage3Row, hit.Identity.ReasonCodes[0]));
        Assert.Equal(("EXACT", "PROFILE_MISSING", "PROFILE_MISSING"), (EnumCodes.Code(hit.Identity.Evidence[EvidenceGroup.Name].Status),
            EnumCodes.Code(hit.Identity.Evidence[EvidenceGroup.Gender].Status), EnumCodes.Code(hit.Identity.Evidence[EvidenceGroup.Nationality].Status)));
        Assert.Equal(statedCode, hit.Identity.Evidence.Values.FirstOrDefault(e => e.Group is EvidenceGroup.StatedBirthDate or EvidenceGroup.StatedGender)?.Detail);
        var c = Assert.Single(hit.Conditions);
        Assert.Equal((ListType.AdverseMedia, ConditionStatus.Hit, LegalStage.Indicted, result), (c.Type, c.Status, c.LegalStage, EnumCodes.Code(hit.PairResult)));
        Assert.Equal([("王大明", true), ("李小華", false)], Assert.Single(a.Documents!).Persons.Select(p => (p.Name, p.Candidate)));
        CodeCatalogAssert.AssertKnown(Input(document), a);
    }

    [Fact]
    public void A_document_person_s_evidence_score_counts_its_record_at_the_news_factor()
    {
        var input = Input(Document("〔本報記者／臺北報導〕被告王大明（男，民國69年5月20日生）涉嫌詐欺，遭臺北地檢署提起公訴。"));
        var score = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27))).Hits).EvidenceScore!;

        var name = Assert.Single(score.Identity.Items, i => i.Of == "NAME");
        Assert.Equal((Aml.Core.Cases.Scoring.SourceKind.AllowlistedNews, 0.6m), (name.Source, name.Reliability));
        Assert.Equal(9.0m, Assert.Single(score.Identity.Items, i => i.Of == "STATED_BIRTH_DATE").Points);
        Assert.Equal(("INDICTED", 48m), (Assert.Single(Assert.Single(score.Conditions).Items).Of, score.Conditions[0].Total));
    }

    [Theory]
    [InlineData(PageCategory.Crime, PageTier.Key)]
    [InlineData(PageCategory.None, PageTier.NotNegative)]
    public void A_page_judgment_is_shown_on_the_case_s_pages_and_changes_nothing_else(PageCategory category, PageTier tier)
    {
        var document = Document("〔本報記者／臺北報導〕被告王大明（男，民國69年5月20日生）涉嫌詐欺，遭臺北地檢署提起公訴。");
        var judgment = new PageJudgment(PageJudgmentStatus.Judged, category, false, tier,
            category == PageCategory.None ? [] : [new PageParty("王大明", PagePartyKind.Person)], "test:0123456789ab");
        var asOf = new DateOnly(2026, 11, 27);
        var plain = CaseAnalyzer.Analyze(Input(document), asOf);
        var judgedInput = Input(document with { PageJudgment = judgment });
        var judged = CaseAnalyzer.Analyze(judgedInput, asOf);

        Assert.Same(judgment, Assert.Single(judged.Documents!).PageJudgment);
        Assert.Null(Assert.Single(plain.Documents!).PageJudgment);
        static string Json(object o) => System.Text.Json.JsonSerializer.Serialize(o, AmlJson.Options);
        Assert.Equal(Json(plain), Json(judged with { Documents = plain.Documents }));
        Assert.Equal(Json(ExplanationBuilder.Build(Input(document), plain)), Json(ExplanationBuilder.Build(judgedInput, judged)));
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

        var hit = Assert.Single(CaseAnalyzer.Analyze(Input(document), asOf: new DateOnly(2026, 11, 27)).Hits);

        Assert.Equal(int.Parse(age, System.Globalization.CultureInfo.InvariantCulture), document.Persons![0].StatedAge);
        var evidence = hit.Identity.Evidence[EvidenceGroup.StatedAge];
        Assert.Equal(code, evidence.Detail);
        var attached = new NewsItem(new("1"), null, "詐欺案起訴", "news.example.test", on, text);
        Assert.Equal(StatedAgeCheck.Check(Subject(), hit.Profile, [attached])! with { Sources = null }, evidence with { Sources = null });
        Assert.Equal(DocumentId.ToString(), Assert.Single(evidence.Sources!));
        Assert.Equal(decision, hit.Identity.Decision);
        Assert.Equal(decision == IdentityDecision.NoMatch ? ReasonCodes.StatedDobConflict : null, hit.Identity.HardConflict);
        var asNews = IdentityDecisionPolicy.Decide(Subject(), hit.Profile with { ProfileKey = ProfileKey.Of("DJ:1") }, attached);
        Assert.Equal((decision, hit.Identity.HardConflict), (asNews.Decision, asNews.HardConflict));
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
        var hit = Assert.Single(analysis.Hits);

        Assert.Equal(("AGE_NOT_COMPARABLE", IdentityDecision.Review, (string?)null),
            (hit.Identity.Evidence[EvidenceGroup.StatedAge].Detail, hit.Identity.Decision, hit.Identity.HardConflict));
        var news = DocumentCandidates.News(document, document.Persons![0]);
        Assert.Equal(((PartialDate?)null, (PartialDate?)new PartialDate(2026, 11, 20)), (news.PublishedOn, news.UpdatedOn));
        var e = Assert.Single(ExplanationBuilder.Build(input, analysis).Hits);
        Assert.Null(Assert.Single(e.Sources).PublishedOn);
        Assert.Contains("網頁未載發布日期，只載更新日期 2026-11-20（UPDATE_DATE），不作報導日期，所載年齡不比對", e.Summary.ExternalData, StringComparison.Ordinal);
    }

    [Fact]
    public void The_customer_named_on_a_document_as_the_victim_raises_no_condition_and_a_document_naming_only_others_adds_no_hit()
    {
        var victim = Document("〔本報記者／臺北報導〕林小華涉嫌以投資名義詐取款項，被害人王大明報案後，警方依詐欺罪嫌移送地檢署偵辦。");
        var hit = Assert.Single(CaseAnalyzer.Analyze(Input(victim), asOf: new DateOnly(2026, 11, 27)).Hits);
        Assert.Equal((ConditionStatus.NotHit, ScreeningAssessment.NotApplicable, (ReviewPriority?)null), (hit.Conditions[0].Status, hit.PairResult, hit.ReviewPriority));
        Assert.Contains(SourceConditions.DocumentPersonNotSuspect, hit.Conditions[0].ReasonCodes);

        var others = Document("〔本報記者／臺北報導〕林小華涉嫌詐欺，遭臺北地檢署提起公訴。");
        var a = CaseAnalyzer.Analyze(Input(others), asOf: new DateOnly(2026, 11, 27));
        Assert.Empty(a.Hits);
        Assert.Equal(ScreeningAssessment.NoHit, CaseLifecycle.Aggregate(a));
        Assert.Equal([("林小華", false)], Assert.Single(a.Documents!).Persons.Select(p => (p.Name, p.Candidate)));
    }

    [Theory]
    [InlineData("〔本報記者／臺北報導〕林小華涉嫌詐欺，遭臺北地檢署提起公訴。證人王大明出庭作證。", ConditionStatus.Unknown, LegalStage.Unknown, "DOCUMENT_STAGE_NOT_READ")]
    [InlineData("〔本報記者／臺北報導〕林小華涉嫌詐欺，遭臺北地檢署提起公訴，證人王大明出庭作證。", ConditionStatus.Hit, LegalStage.Indicted, "")]
    [InlineData("前法官王大明因收賄遭判處有期徒刑10年。", ConditionStatus.Hit, LegalStage.Convicted, "")]
    [InlineData("律師王大明因詐欺遭判處有期徒刑10年。", ConditionStatus.Unknown, LegalStage.Convicted, "DOCUMENT_ROLE_AGAINST_CONVICTION")]
    public void The_customer_named_on_a_document_as_a_witness_a_former_official_or_a_convicted_one_is_not_concluded_no_suspect(string text, ConditionStatus status, LegalStage stage, string codes)
    {
        var hit = Assert.Single(CaseAnalyzer.Analyze(Input(Document(text)), asOf: new DateOnly(2026, 11, 27)).Hits);

        var c = Assert.Single(hit.Conditions);
        Assert.Equal((status, stage, codes, ScreeningAssessment.Review), (c.Status, c.LegalStage, string.Join(",", c.ReasonCodes), hit.PairResult));
    }

    [Fact]
    public void A_document_hit_is_explained_with_the_document_as_its_cited_source()
    {
        var input = Input(Document("〔本報記者／臺北報導〕被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。"));
        var e = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27))).Hits);

        var source = Assert.Single(e.Sources);
        Assert.Equal(("S1", DocumentId.ToString(), "news.example.test：詐欺案起訴", Url, "2026-11-20", SourceUse.LegalStage), (source.Ref, source.Id, source.Name, source.Url, source.RetrievedOn, source.UsedFor));
        Assert.Equal(($"{DocumentId}-1", $"WEB:{DocumentId}-1", true), (e.ProfileId.Value, e.ProfileKey.ToString(), e.AttachedNews));
        Assert.StartsWith($"收到網頁的人物 WEB:{DocumentId}-1[S1]判定為 ", e.Summary.ExternalData, StringComparison.Ordinal);
        Assert.Equal("王大明", Assert.Single(e.NewsDigest!.People).Name);
    }
}
