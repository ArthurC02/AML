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
using Aml.Infra.Cases.Txt;
using Aml.Tests.Synthetic;
using Aml.Tests.Unit.Cases;

namespace Aml.Tests.Unit.Pages;

/// <summary>
/// The persons of a received page matched against a Case (external-sources.md#common-path): a candidate by the pipeline's
/// own name comparison (EXACT only), a source record that carries names alone, the page as its attached text, the
/// condition from the stage the page reading gave, and the pair through the existing matrix. The customer is 王大明, a man
/// born 1980-05-20 (民國69年), Taiwanese.
/// </summary>
public class PageCandidateTests
{
    private const string PageId = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string Url = "https://news.example.test/a/1";

    private static ScreenedSubject Subject(string name = "王大明") =>
        new(SubjectRole.Customer, null, [name], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);

    private static PagePerson Person(string name, string[] forms, NewsParty? party = null, LegalStage stage = LegalStage.Alleged,
        PersonReadBy readBy = PersonReadBy.RuleRead, string[]? stageCodes = null) =>
        new($"WEB:{PageId}-1", name, forms, [], party, [], [], null, [], null, stage, stage == LegalStage.Unknown ? null : StageBasis.Keyword, null,
            stageCodes ?? [], [], readBy);

    private static PageRecord Page(string text) =>
        new(PageId, Url, PageStatus.Read, new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero), null, Url, "text/html", "詐欺案起訴",
            new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero), "C0FFEE", text, PageReadings.Read(PageId, text, null, []).Persons, []);

    private static CaseInput Input(PageRecord page, ScreenedSubject? subject = null) =>
        new(subject ?? Subject(), [], new Dictionary<string, SourceProfile>(), new Dictionary<string, IReadOnlyList<NewsItem>>(), [], Pages: [page]);

    [Theory]
    [InlineData("王大明", "王大明", "EXACT", null, true)]
    [InlineData("王大明", "王大明|王男", "EXACT", null, true)]
    [InlineData("鍾大明", "鐘大明", "EXACT", "VARIANT_CHARACTERS", true)]
    [InlineData("王大明", "王大名", "PARTIAL", "NOT_IDENTICAL_AFTER_NORMALIZATION（Jaro-Winkler 0.82，Levenshtein 1，DISSIMILAR）", false)]
    [InlineData("王大明", "林小華", "PARTIAL", "NOT_IDENTICAL_AFTER_NORMALIZATION（Jaro-Winkler 0.00，Levenshtein 3，DISSIMILAR）", false)]
    [InlineData("王明", "王○明", "PROFILE_MISSING", "REDACTED_NAME", false)]
    public void A_page_person_is_a_candidate_only_when_a_written_name_is_exact_and_every_person_is_recorded(
        string subject, string forms, string status, string? detail, bool candidate)
    {
        var written = forms.Split('|');
        var page = Page("x") with { Persons = [Person(written[0], written)] };

        var person = Assert.Single(PageCandidates.Screen(Subject(subject), page).Persons);

        Assert.Equal(($"WEB:{PageId}-1", written[0], status, detail, RetrievalMode.SourcePage, candidate),
            (person.ProfileKey, person.Name, EnumCodes.Code(person.NameStatus), person.NameDetail, person.Mode, person.Candidate));
    }

    [Fact]
    public void A_page_person_as_a_source_record_carries_its_unmasked_names_only_and_the_page_as_its_attached_text()
    {
        var page = Page("被告王大明涉嫌詐欺。") with { PublishedOn = new PartialDate(2026, 11, 19), PublishedOnSource = PublicationSource.Metadata };
        // A masked form (even masked at its first character) and an empty form are no names.
        var person = Person("王大明", ["王男", "王大明", "王○明", "○大明", ""], readBy: PersonReadBy.ModelRead);

        var profile = PageCandidates.Profile(person);
        Assert.Equal(($"WEB:{PageId}-1", "王大明,王男", "Person", Findings.ModelRead),
            (profile.ProfileKey, string.Join(",", profile.Names), profile.RecordType, string.Join(",", profile.Findings)));
        Assert.True(profile.Gender is null && profile.DatesOfBirth.Count == 0 && profile.Citizenship.Count == 0 && profile.Categories.Count == 0 && profile.Sources.Count == 0);
        Assert.Empty(PageCandidates.Profile(person with { ReadBy = PersonReadBy.RuleRead }).Findings);

        var news = PageCandidates.News(page, person);
        Assert.Equal(($"{PageId}-1", PageId, "詐欺案起訴", "news.example.test", (PartialDate?)new PartialDate(2026, 11, 19), (PartialDate?)null, page.Text, Url, "2026-11-20"),
            (news.ProfileId, news.DocumentId, news.Title, news.Publisher, news.PublishedOn, news.UpdatedOn, news.Text, news.Url, news.RetrievedOn));
        var bare = PageCandidates.News(page with { Title = null, Text = null }, person);
        Assert.Equal(("", ""), (bare.Title, bare.Text));
        // The finding is the person's own readBy code, so it reads the same in the catalog.
        Assert.Equal(Findings.ModelRead, EnumCodes.Code(PersonReadBy.ModelRead));
    }

    // The page behind a WEB: key, a person's or a firm's; none for a key no page holds, or an input without pages.
    [Fact]
    public void A_web_key_finds_the_page_that_holds_its_person_or_firm()
    {
        const string OtherId = "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";
        var judged = new PageJudgment(PageJudgmentStatus.Judged, PageCategory.Crime, false, PageTier.Key, [new PageParty("鼎盛資產管理公司", PagePartyKind.Firm)], "test:0123456789ab");
        var firmPage = Page("y") with { PageId = OtherId, Persons = null, Judgment = judged };
        var personPage = Page("x") with { Persons = [Person("王大明", ["王大明"])] };
        var input = Input(personPage) with { Pages = [firmPage, personPage] };

        Assert.Same(personPage, PageCandidates.Find(input, $"WEB:{PageId}-1"));
        Assert.Same(firmPage, PageCandidates.Find(input, $"WEB:{OtherId}-F1"));
        Assert.Null(PageCandidates.Find(input, $"WEB:{OtherId}-9"));
        Assert.Null(PageCandidates.Find(input with { Pages = null }, $"WEB:{PageId}-1"));
        // A page without persons screens none.
        Assert.Empty(PageCandidates.Screen(Subject(), firmPage).Persons);
    }

    // The page's text as attached text is its reading fold (the rules read it so); the stored page keeps the text as fetched.
    [Fact]
    public void A_page_as_attached_text_is_its_reading_fold_and_the_stored_page_is_unchanged()
    {
        const string stored = "被告\U0000F9E1小明（Ａ１）涉嫌詐欺。";
        var page = Page(stored);
        var news = PageCandidates.News(page, Assert.Single(page.Persons!));
        Assert.Equal(("被告李小明（A1）涉嫌詐欺。", stored), (news.Text, page.Text));
    }

    [Theory]
    [InlineData(PersonReadBy.RuleRead, NewsParty.Suspect, LegalStage.Alleged, "", "HIT", "")]
    [InlineData(PersonReadBy.RuleRead, null, LegalStage.Indicted, "", "HIT", "")]
    [InlineData(PersonReadBy.RuleRead, NewsParty.Victim, LegalStage.Alleged, "", "NOT_HIT", "PAGE_PERSON_NOT_SUSPECT")]
    // The stage's own codes come first, the condition's after them.
    [InlineData(PersonReadBy.RuleRead, NewsParty.Victim, LegalStage.Alleged, "STAGE_SECOND_LOOK_CONFIRMED", "NOT_HIT", "STAGE_SECOND_LOOK_CONFIRMED,PAGE_PERSON_NOT_SUSPECT")]
    // 證人 does not show the person is no suspect (a co-defendant testifying is written so): the stage decides.
    [InlineData(PersonReadBy.RuleRead, NewsParty.Witness, LegalStage.Indicted, "", "HIT", "")]
    [InlineData(PersonReadBy.RuleRead, NewsParty.Witness, LegalStage.Unknown, "", "UNKNOWN", "PAGE_STAGE_NOT_READ")]
    [InlineData(PersonReadBy.RuleRead, NewsParty.Official, LegalStage.Convicted, "", "NOT_HIT", "PAGE_PERSON_NOT_SUSPECT")]
    [InlineData(PersonReadBy.ModelRead, NewsParty.Victim, LegalStage.Alleged, "", "HIT", "")]
    [InlineData(PersonReadBy.ModelRead, NewsParty.Witness, LegalStage.Unknown, "", "UNKNOWN", "PAGE_STAGE_NOT_READ")]
    [InlineData(PersonReadBy.RuleRead, null, LegalStage.Unknown, "", "UNKNOWN", "PAGE_STAGE_NOT_READ")]
    [InlineData(PersonReadBy.RuleRead, null, LegalStage.Unknown, "STAGE_READERS_DISAGREE", "UNKNOWN", "STAGE_READERS_DISAGREE")]
    [InlineData(PersonReadBy.RuleRead, null, LegalStage.Unknown, "STAGE_READER_NO_ANSWER", "UNKNOWN", "STAGE_READER_NO_ANSWER")]
    public void A_page_person_s_condition_is_the_stage_the_page_reading_gave_and_a_role_word_the_rules_read_that_is_no_suspect_s_raises_none(
        PersonReadBy readBy, NewsParty? party, LegalStage stage, string stageCodes, string status, string codes)
    {
        var person = Person("王大明", ["王大明"], party, stage, readBy, stageCodes.Length == 0 ? [] : [stageCodes]);

        var c = Assert.Single(SourceConditions.FromPage(person, PageCandidates.Profile(person), AmlRelevanceStated.Read("王大明涉嫌詐欺。", PageCandidates.Profile(person).Names)));

        Assert.Equal((ListType.AdverseMedia, status, ConditionBasis.PageReading, stage, person.StageBasis, codes),
            (c.Type, EnumCodes.Code(c.Status), c.Basis, c.LegalStage, c.LegalStageBasis, string.Join(",", c.ReasonCodes)));
    }

    [Theory]
    // The birth date written next to the name is a value stated in a source (docs/decisions.md#sources-and-list-types): equal agrees (MEDIUM, row 5); a date
    // within two years of the customer's (1980-05-20) is neutral (row 6); one more than two years off concludes NO_MATCH
    // (STATED_DOB_CONFLICT, user 2026-11-27), NO_HIT on the raised condition.
    [InlineData("（男，民國69年5月20日生）", "REVIEW", 5, "PARTIAL_SUPPORT_ONLY", "NEWS_BIRTH_DATE_AGREES", "REVIEW")]
    [InlineData("（男，民國70年5月20日生）", "REVIEW", 6, "NO_NON_PREREQUISITE_SUPPORT", "PAGE_BIRTH_DATE_WITHIN_TOLERANCE", "REVIEW")]
    [InlineData("（男，民國73年5月20日生）", "NO_MATCH", null, "STATED_DOB_CONFLICT", "NEWS_BIRTH_DATE_DIFFERENCE", "NO_HIT")]
    [InlineData("（女）", "REVIEW", 6, "NO_NON_PREREQUISITE_SUPPORT", "NEWS_GENDER_DIFFERENCE", "REVIEW")]
    [InlineData("", "REVIEW", 6, "NO_NON_PREREQUISITE_SUPPORT", null, "REVIEW")]
    public void A_page_person_named_as_the_customer_is_compared_as_attached_news_is(string stated, string decision, int? row, string reason, string? statedCode, string result)
    {
        var page = Page($"〔本報記者／臺北報導〕被告王大明{stated}涉嫌詐欺，遭臺北地檢署提起公訴。\n證人李小華到庭。");

        var a = CaseAnalyzer.Analyze(Input(page), asOf: new DateOnly(2026, 11, 27));

        var hit = Assert.Single(a.Hits);
        Assert.Equal(($"WEB:{PageId}-1", 0, decision, row, reason), (hit.Profile.ProfileKey, hit.CandidateRows, EnumCodes.Code(hit.Identity.Decision), hit.Identity.Stage3Row, hit.Identity.ReasonCodes[0]));
        Assert.Equal(("EXACT", "PROFILE_MISSING", "PROFILE_MISSING"), (EnumCodes.Code(hit.Identity.Evidence[EvidenceGroup.Name].Status),
            EnumCodes.Code(hit.Identity.Evidence[EvidenceGroup.Gender].Status), EnumCodes.Code(hit.Identity.Evidence[EvidenceGroup.Nationality].Status)));
        Assert.Equal(statedCode, hit.Identity.Evidence.Values.FirstOrDefault(e => e.Group is EvidenceGroup.StatedBirthDate or EvidenceGroup.StatedGender)?.Detail);
        var c = Assert.Single(hit.Conditions);
        Assert.Equal((ListType.AdverseMedia, ConditionStatus.Hit, LegalStage.Indicted, result), (c.Type, c.Status, c.LegalStage, EnumCodes.Code(hit.PairResult)));
        // Every person of the page is recorded, the one whose name does not correspond too.
        Assert.Equal([("王大明", true), ("李小華", false)], Assert.Single(a.Pages!).Persons.Select(p => (p.Name, p.Candidate)));
        CodeCatalogTests.AssertKnown(Input(page), a);
    }

    // Through the builder, a page person's own fields count at the news factor (scoring-rule.md#source-reliability), as its
    // stated birth date (MEDIUM 15 × 0.6) and its condition (INDICTED 80 × 0.6) do.
    [Fact]
    public void A_page_person_s_evidence_score_counts_its_record_at_the_news_factor()
    {
        var input = Input(Page("〔本報記者／臺北報導〕被告王大明（男，民國69年5月20日生）涉嫌詐欺，遭臺北地檢署提起公訴。"));
        var score = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27))).Hits).EvidenceScore!;

        var name = Assert.Single(score.Identity.Items, i => i.Of == "NAME");
        Assert.Equal((Aml.Core.Cases.Scoring.SourceKind.AllowlistedNews, 0.6m), (name.Source, name.Reliability));
        Assert.Equal(9.0m, Assert.Single(score.Identity.Items, i => i.Of == "STATED_BIRTH_DATE").Points);
        Assert.Equal(("INDICTED", 48m), (Assert.Single(Assert.Single(score.Conditions).Items).Of, score.Conditions[0].Total));
    }

    // For a natural-person subject the page judgment is displayed only (external-sources.md#page-judgment): result.pages[]
    // shows it, and the identity decision, the condition, the candidates and the score are the same with any judgment and
    // without one. A legal person's firms: PageFirmCandidateTests.
    [Theory]
    [InlineData(PageCategory.Crime, PageTier.Key)]
    [InlineData(PageCategory.None, PageTier.NotNegative)]
    public void A_page_judgment_is_shown_on_the_case_s_pages_and_changes_nothing_else(PageCategory category, PageTier tier)
    {
        var page = Page("〔本報記者／臺北報導〕被告王大明（男，民國69年5月20日生）涉嫌詐欺，遭臺北地檢署提起公訴。");
        var judgment = new PageJudgment(PageJudgmentStatus.Judged, category, false, tier,
            category == PageCategory.None ? [] : [new PageParty("王大明", PagePartyKind.Person)], "test:0123456789ab");
        var asOf = new DateOnly(2026, 11, 27);
        var plain = CaseAnalyzer.Analyze(Input(page), asOf);
        var judgedInput = Input(page with { Judgment = judgment });
        var judged = CaseAnalyzer.Analyze(judgedInput, asOf);

        Assert.Same(judgment, Assert.Single(judged.Pages!).Judgment);
        Assert.Null(Assert.Single(plain.Pages!).Judgment);
        static string Json(object o) => System.Text.Json.JsonSerializer.Serialize(o, CaseJson.Options);
        Assert.Equal(Json(plain), Json(judged with { Pages = plain.Pages }));
        Assert.Equal(Json(ExplanationBuilder.Build(Input(page), plain)), Json(ExplanationBuilder.Build(judgedInput, judged)));
    }

    [Theory]
    // The customer, born 1980-05-20, is 46 on 2026-11-20. With the page's publication date the stated age is compared as an
    // attached news's at its report date (±2 years compatible); beyond, the birth interval it gives is more than two years
    // from the customer's, which concludes NO_MATCH (STATED_DOB_CONFLICT) on a page as in attached news of a list Profile
    // without a DOB. Without the date it is recorded and not compared.
    [InlineData("46", "2026-11-20", "AGE_COMPATIBLE_AT_REPORT", IdentityDecision.Review)]
    [InlineData("44", "2026-11-20", "AGE_COMPATIBLE_AT_REPORT", IdentityDecision.Review)]
    [InlineData("43", "2026-11-20", "AGE_DIFFERENCE_AT_REPORT", IdentityDecision.NoMatch)]
    [InlineData("60", "2026-11-20", "AGE_DIFFERENCE_AT_REPORT", IdentityDecision.NoMatch)]
    [InlineData("60", null, "AGE_NOT_COMPARABLE", IdentityDecision.Review)]
    public void A_stated_age_on_a_page_is_compared_at_its_publication_date_exactly_as_attached_news_at_its_report_date(string age, string? publishedOn, string code,
        IdentityDecision decision)
    {
        var text = $"〔本報記者／臺北報導〕被告王大明（{age}歲）涉嫌詐欺，遭臺北地檢署提起公訴。";
        var on = PartialDate.Parse(publishedOn);
        var page = Page(text) with { PublishedOn = on, PublishedOnSource = on is null ? PublicationSource.Missing : PublicationSource.Metadata };

        var hit = Assert.Single(CaseAnalyzer.Analyze(Input(page), asOf: new DateOnly(2026, 11, 27)).Hits);

        Assert.Equal(int.Parse(age, System.Globalization.CultureInfo.InvariantCulture), page.Persons![0].StatedAge);
        var evidence = hit.Identity.Evidence[EvidenceGroup.StatedAge];
        Assert.Equal(code, evidence.Detail);
        // The same evidence and decision as attached news of a list Profile (no DOB) with that report date; the page's
        // evidence rests on the page, named by its id, the item's on the item (<key>#news).
        var attached = new NewsItem("1", null, "詐欺案起訴", "news.example.test", on, text);
        Assert.Equal(StatedAgeCheck.Check(Subject(), hit.Profile, attached)! with { Sources = null }, evidence with { Sources = null });
        Assert.Equal(PageId, Assert.Single(evidence.Sources!));
        Assert.Equal(decision, hit.Identity.Decision);
        Assert.Equal(decision == IdentityDecision.NoMatch ? ReasonCodes.StatedDobConflict : null, hit.Identity.HardConflict);
        var asNews = IdentityDecisionPolicy.Decide(Subject(), hit.Profile with { ProfileKey = "DJ:1" }, attached);
        Assert.Equal((decision, hit.Identity.HardConflict), (asNews.Decision, asNews.HardConflict));
    }

    [Theory]
    // An update date standing in for the publication date (UPDATE_DATE) is shown, never the report date: it may lie after publication
    // by a gap such a page cannot show (external-sources.md#publication-date), so even an age 14 years off is not compared and concludes nothing.
    [InlineData("46")]
    [InlineData("60")]
    public void A_stated_age_on_a_page_dated_only_by_its_update_date_is_not_compared_and_the_date_is_shown_as_an_update(string age)
    {
        var page = Page($"〔本報記者／臺北報導〕被告王大明（{age}歲）涉嫌詐欺，遭臺北地檢署提起公訴。") with
        {
            PublishedOn = new PartialDate(2026, 11, 20),
            PublishedOnSource = PublicationSource.UpdateDate,
        };
        var input = Input(page);
        var analysis = CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27));
        var hit = Assert.Single(analysis.Hits);

        Assert.Equal(("AGE_NOT_COMPARABLE", IdentityDecision.Review, (string?)null),
            (hit.Identity.Evidence[EvidenceGroup.StatedAge].Detail, hit.Identity.Decision, hit.Identity.HardConflict));
        var news = PageCandidates.News(page, page.Persons![0]);
        Assert.Equal(((PartialDate?)null, (PartialDate?)new PartialDate(2026, 11, 20)), (news.PublishedOn, news.UpdatedOn));
        var e = Assert.Single(ExplanationBuilder.Build(input, analysis).Hits);
        Assert.Null(Assert.Single(e.Sources).PublishedOn);
        Assert.Contains("網頁未載發布日期，只載更新日期 2026-11-20（UPDATE_DATE），不作報導日期，所載年齡不比對", e.Summary.ExternalData, StringComparison.Ordinal);
    }

    [Fact]
    public void The_customer_named_on_a_page_as_the_victim_raises_no_condition_and_a_page_naming_only_others_adds_no_hit()
    {
        var victim = Page("〔本報記者／臺北報導〕林小華涉嫌以投資名義詐取款項，被害人王大明報案後，警方依詐欺罪嫌移送地檢署偵辦。");
        var hit = Assert.Single(CaseAnalyzer.Analyze(Input(victim), asOf: new DateOnly(2026, 11, 27)).Hits);
        Assert.Equal((ConditionStatus.NotHit, ScreeningAssessment.NotApplicable, (ReviewPriority?)null), (hit.Conditions[0].Status, hit.PairResult, hit.ReviewPriority));
        Assert.Contains(SourceConditions.PagePersonNotSuspect, hit.Conditions[0].ReasonCodes);

        var others = Page("〔本報記者／臺北報導〕林小華涉嫌詐欺，遭臺北地檢署提起公訴。");
        var a = CaseAnalyzer.Analyze(Input(others), asOf: new DateOnly(2026, 11, 27));
        Assert.Empty(a.Hits);
        Assert.Equal(ScreeningAssessment.NoHit, CaseLifecycle.Aggregate(a));
        Assert.Equal([("林小華", false)], Assert.Single(a.Pages!).Persons.Select(p => (p.Name, p.Candidate)));
    }

    // 證人 concludes nothing (a co-defendant testifying is written so): with no stage read for the witness the condition is
    // UNKNOWN; a stage the rules read for the name (here the indictment in the witness's own sentence) gives HIT. Either way
    // the pair waits on review, never NOT_APPLICABLE.
    [Theory]
    [InlineData("〔本報記者／臺北報導〕林小華涉嫌詐欺，遭臺北地檢署提起公訴。證人王大明出庭作證。", ConditionStatus.Unknown, LegalStage.Unknown, "PAGE_STAGE_NOT_READ")]
    [InlineData("〔本報記者／臺北報導〕林小華涉嫌詐欺，遭臺北地檢署提起公訴，證人王大明出庭作證。", ConditionStatus.Hit, LegalStage.Indicted, "")]
    public void The_customer_named_on_a_page_as_a_witness_is_not_concluded_no_suspect(string text, ConditionStatus status, LegalStage stage, string codes)
    {
        var hit = Assert.Single(CaseAnalyzer.Analyze(Input(Page(text)), asOf: new DateOnly(2026, 11, 27)).Hits);

        var c = Assert.Single(hit.Conditions);
        Assert.Equal((status, stage, codes, ScreeningAssessment.Review), (c.Status, c.LegalStage, string.Join(",", c.ReasonCodes), hit.PairResult));
    }

    [Fact]
    public void A_page_hit_is_explained_with_the_page_as_its_cited_source()
    {
        var input = Input(Page("〔本報記者／臺北報導〕被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。"));
        var e = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27))).Hits);

        var source = Assert.Single(e.Sources);
        Assert.Equal(("S1", PageId, "news.example.test：詐欺案起訴", Url, "2026-11-20", SourceUse.LegalStage), (source.Ref, source.Id, source.Name, source.Url, source.RetrievedOn, source.UsedFor));
        Assert.Equal(($"{PageId}-1", $"WEB:{PageId}-1", true), (e.ProfileId, e.ProfileKey, e.AttachedNews));
        Assert.StartsWith($"收到網頁的人物 WEB:{PageId}-1[S1]判定為 ", e.Summary.ExternalData, StringComparison.Ordinal);
        Assert.Equal("王大明", Assert.Single(e.NewsDigest!.People).Name);
    }

    // A file pinned before the page lost its job ids may still name them, null: it reads as the same page.
    [Theory]
    [InlineData("")]
    [InlineData("\"jobId\":null,\"batchId\":null,")]
    public void A_page_snapshot_in_the_case_files_is_read_as_the_page_with_its_hash_and_never_as_an_attachment(string earlierProperties)
    {
        var written = PageSnapshots.Write(Page("被告王大明涉嫌詐欺。"));
        Assert.DoesNotContain("jobId", written, StringComparison.Ordinal);
        var files = new Dictionary<string, string>(SyntheticCaseGenerator.Generate()[0].Files)
        {
            [PageSnapshots.FileName(PageId)] = "{" + earlierProperties + written[1..],
        };

        var input = TxtCaseReader.ReadFiles(files);

        Assert.Equal("被告王大明涉嫌詐欺。", Assert.Single(input.Pages!).Text);
        Assert.Matches("^[0-9A-F]{64}$", input.SourceHashes![PageSnapshots.FileName(PageId)]);
        Assert.DoesNotContain(input.Subject.Findings, f => f.StartsWith(TxtCaseReader.UnsupportedAttachment, StringComparison.Ordinal));
        Assert.Equal(PageSnapshots.TextHash("被告王大明涉嫌詐欺。"), AnalysisLineage.Of(input, [], new DateOnly(2026, 11, 27), "test").Pages!.Single().TextHash);
        Assert.Throws<CaseInputException>(() => TxtCaseReader.ReadFiles(new Dictionary<string, string>(files) { [PageSnapshots.FileName(PageId)] = "{}" }));
    }

    [Theory]
    [InlineData("DJ:123", "123", "DJ:123")]
    [InlineData("dj:123", "123", "DJ:123")]
    [InlineData("123", "123", "DJ:123")]
    [InlineData("WEB:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef-2", "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef-2", "WEB:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef-2")]
    [InlineData("web:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef-2", "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef-2", "WEB:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef-2")]
    public void A_web_key_keeps_its_namespace_where_a_list_key_takes_DJ(string value, string id, string key) =>
        Assert.Equal((id, key), (ProfileKeys.IdOf(value), ProfileKeys.KeyOf(value)));

    [Fact]
    public void A_missing_stage_answer_on_a_page_person_is_no_reason_to_retry_the_case_but_one_on_a_list_profile_is()
    {
        var person = Person("王大明", ["王大明"], stage: LegalStage.Unknown, stageCodes: [StageVote.ReaderNoAnswer]);
        var page = Page("王大明涉嫌詐欺。") with { Persons = [person] };
        var analysis = CaseAnalyzer.Analyze(Input(page), asOf: new DateOnly(2026, 11, 27));
        Assert.Equal(ConditionStatus.Unknown, Assert.Single(analysis.Hits).Conditions[0].Status);
        Assert.False(CaseLifecycle.StageAnswerMissing(analysis));

        var listed = analysis.Hits[0] with { Conditions = [analysis.Hits[0].Conditions[0] with { Basis = ConditionBasis.CategoryMapping }] };
        Assert.True(CaseLifecycle.StageAnswerMissing(analysis with { Hits = [listed] }));
    }
}
