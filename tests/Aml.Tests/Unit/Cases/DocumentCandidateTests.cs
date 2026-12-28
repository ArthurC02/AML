using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Tests.Unit.Cases.NamedOnDocument;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(DocumentCandidates))]
public class DocumentCandidateTests
{
    private static readonly DocumentId DocumentId = Id;

    private static DocumentPerson Person(string name, string[] forms, NewsPartyRole? party = null, LegalStage stage = LegalStage.Alleged,
        PersonReadBy readBy = PersonReadBy.RuleRead) =>
        new(ProfileKey.Of($"WEB:{DocumentId}-1"), name, forms, [], party, [], [], null, [], null, stage, stage == LegalStage.Unknown ? null : StageBasis.Keyword, [], readBy);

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

        var news = DocumentCandidates.News(document);
        Assert.Equal((DocumentId.ToString(), "詐欺案起訴", "news.example.test", (PartialDate?)new PartialDate(2026, 11, 19), (PartialDate?)null, document.Text, Url, "2026-11-20"),
            (news.ItemId, news.Title, news.Publisher, news.PublishedOn, news.UpdatedOn, news.Text, news.Url, news.RetrievedOn));
        var bare = DocumentCandidates.News(document with { Title = null, Text = null });
        Assert.Equal(("", ""), (bare.Title, bare.Text));
        Assert.Equal(Findings.ModelRead, EnumCodes.Code(PersonReadBy.ModelRead));
    }

    [Fact]
    public void A_web_key_finds_the_document_that_holds_its_person_or_firm()
    {
        var otherId = DocumentId.Parse("fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210");
        var assessed = new PageAssessment(PageAssessmentStatus.Assessed, PageCategory.Crime, false, PageTier.Key, [new PageParty("鼎盛資產管理公司", PagePartyKind.Firm)], "test:0123456789ab");
        var firmDocument = Document("y") with { DocumentId = otherId, Persons = null, PageAssessment = assessed };
        var personDocument = Document("x") with { Persons = [Person("王大明", ["王大明"])] };
        var input = Input(personDocument) with { Documents = [firmDocument, personDocument] };

        Assert.Same(personDocument, input.DocumentOf(ProfileKey.Of($"WEB:{DocumentId}-1")));
        Assert.Same(firmDocument, input.DocumentOf(ProfileKey.Of($"WEB:{otherId}-F1")));
        Assert.Null(input.DocumentOf(ProfileKey.Of($"WEB:{otherId}-9")));
        Assert.Null((input with { Documents = null }).DocumentOf(ProfileKey.Of($"WEB:{DocumentId}-1")));
        Assert.Empty(DocumentCandidates.Screen(Subject(), firmDocument).Persons);
    }

    [Fact]
    public void A_document_as_attached_text_is_its_reading_fold_and_the_stored_document_is_unchanged()
    {
        const string stored = "被告\U0000F9E1小明（Ａ１）涉嫌詐欺。";
        var document = Document(stored);
        var news = DocumentCandidates.News(document);
        Assert.Equal(("被告李小明（A1）涉嫌詐欺。", stored), (news.Text, document.Text));
    }

    [Theory]
    [InlineData(PersonReadBy.RuleRead, NewsPartyRole.Victim, LegalStage.Alleged, "STAGE_SECOND_LOOK_CONFIRMED", "NOT_HIT", "STAGE_SECOND_LOOK_CONFIRMED,DOCUMENT_PERSON_NOT_SUSPECT")]
    [InlineData(PersonReadBy.RuleRead, NewsPartyRole.Official, LegalStage.Convicted, "STAGE_SECOND_LOOK_CONFIRMED", "UNKNOWN", "STAGE_SECOND_LOOK_CONFIRMED,DOCUMENT_ROLE_AGAINST_CONVICTION")]
    [InlineData(PersonReadBy.ModelRead, NewsPartyRole.Official, LegalStage.Convicted, "", "HIT", "")]
    [InlineData(PersonReadBy.ModelRead, NewsPartyRole.Victim, LegalStage.Alleged, "", "HIT", "")]
    [InlineData(PersonReadBy.RuleRead, null, LegalStage.Unknown, "STAGE_READERS_DISAGREE", "UNKNOWN", "STAGE_READERS_DISAGREE")]
    public void A_document_person_s_condition_is_the_stage_the_reading_gave_and_a_role_word_the_rules_read_that_is_no_suspect_s_raises_none(
        PersonReadBy readBy, NewsPartyRole? party, LegalStage stage, string stageCodes, string status, string codes)
    {
        var person = Person("王大明", ["王大明"], party, stage, readBy);

        var c = Assert.Single(SourceConditions.FromDocument(person, DocumentCandidates.Profile(person),
            person.ReadByTheRules("王大明涉嫌詐欺。") with { ReasonCodes = stageCodes.Length == 0 ? [] : [stageCodes] }));

        Assert.Equal((ListType.AdverseMedia, status, ConditionBasis.DocumentReading, stage, person.StageBasis, codes),
            (c.Type, EnumCodes.Code(c.Status), c.Basis, c.LegalStage, c.LegalStageBasis, string.Join(",", c.ReasonCodes)));
    }

    [Fact]
    public void The_models_votes_reach_a_page_person_s_condition_as_does_that_the_platform_was_not_asked_and_without_models_the_rules_stage_stands()
    {
        var input = Input(Document("被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。"));
        (LegalStage?, string?, string, int?) Condition(CaseAnalysis analysis) =>
            Assert.Single(Assert.Single(analysis.Alerts).Conditions) is var c ? (c.LegalStage, c.LegalStageBasis, string.Join(",", c.ReasonCodes), c.StageReaders?.Count) : default;

        Assert.Equal((LegalStage.Unknown, StageBasis.VoteSplit, "STAGE_READERS_DISAGREE", 3), Condition(CaseAnalyzer.Analyze(input, TestDates.AsOf,
            [new FakeStageReader(StageReaderNames.Classifier, LegalStage.Convicted), new FakeStageReader(StageReaderNames.LanguageModel, LegalStage.Acquitted)])));
        Assert.Equal((LegalStage.Indicted, StageBasis.Keyword, "", null), Condition(CaseAnalyzer.Analyze(input, TestDates.AsOf)));
        Assert.Equal((LegalStage.Unknown, null, "STAGE_NEWS_NOT_READ", null), Condition(CaseAnalyzer.Analyze(input, TestDates.AsOf,
            new Dictionary<string, NewsStageReading> { [$"WEB:{DocumentId}-1"] = NewsStageReading.NotRead })));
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
        string Read(NewsPartyRole? party)
        {
            var person = Person("張文華", ["張文華"], party, stage);
            var c = Assert.Single(SourceConditions.FromDocument(person, DocumentCandidates.Profile(person), person.ReadByTheRules("張文華出席。")));
            return $"{EnumCodes.Code(c.Status)} {string.Join(",", c.ReasonCodes)}";
        }
        Assert.Equal([suspect, victim, witness, official, noParty],
            new[] { Read(NewsPartyRole.Suspect), Read(NewsPartyRole.Victim), Read(NewsPartyRole.Witness), Read(NewsPartyRole.Official), Read(null) });
    }
}
