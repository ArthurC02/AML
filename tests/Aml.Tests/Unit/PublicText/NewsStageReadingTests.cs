using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Core.PublicTextReading.Stages.LegalStage;

namespace Aml.Tests.Unit.PublicText;

/// <summary>
/// The stage reading of a Profile's attached news (NewsStageReading): read once from the texts and the Profile's names,
/// then decided from without the texts or the stage readers (watchlist-and-adverse-information.md#three-readers,
/// #several-news-items, #aml-relevance-of-adverse-news). Invented texts; stub models.
/// </summary>
public class NewsStageReadingTests
{
    private const string Indicts = "檢方今日起訴張文華。";
    private const string Convicts = "臺北地方法院今天依業務侵占罪判處張文華有期徒刑一年。";
    private static readonly string[] Names = ["張文華"];

    private sealed class Model(string name, Func<string, LegalStage?> stage) : IStageReader
    {
        public int Calls { get; private set; }
        public string Name => name;
        public StageAnswer? Read(string text, IReadOnlyList<string> names)
        {
            Calls++;
            return stage(text) is { } s ? new(s) : null;
        }
    }

    private static Model Classifier(Func<string, LegalStage?> stage) => new(StageReaderNames.Classifier, stage);
    private static Model Llm(Func<string, LegalStage?> stage) => new(StageReaderNames.LanguageModel, stage);

    // Each model reads what the rules read: indicted in Indicts, convicted in Convicts.
    private static LegalStage? AsRules(string text) => text.Contains("判處", StringComparison.Ordinal) ? Convicted : Indicted;

    private static (string, LegalStage?, int?)[] Readers(NewsStageReading r) => [.. r.StageReaders!.Select(x => (x.Reader, x.Stage, x.Item))];

    [Fact]
    public void Three_readers_alike_give_the_stage_by_a_unanimous_vote()
    {
        var r = NewsStageReading.Read([Indicts], Names, [Classifier(_ => Indicted), Llm(_ => Indicted)])!;

        Assert.Equal((Indicted, StageBasis.VoteUnanimous), (r.Stage, r.Basis));
        Assert.Empty(r.ReasonCodes);
        Assert.Equal([("rules", Indicted, null), ("classifier", Indicted, null), ("llm", Indicted, null)], Readers(r));
        Assert.Equal(StageBasis.Keyword, r.StageReaders![0].Basis);
        Assert.Equal(new AmlRelevanceStated(false, false, false), r.Relevance);
    }

    [Fact]
    public void Two_alike_against_one_leave_the_stage_unknown()
    {
        var r = NewsStageReading.Read([Indicts], Names, [Classifier(_ => Convicted), Llm(_ => Indicted)])!;

        Assert.Equal((Unknown, StageBasis.VoteMajority), (r.Stage, r.Basis));
        Assert.Equal([StageVote.ReadersDisagree], r.ReasonCodes);
        Assert.Equal([("rules", Indicted, null), ("classifier", Convicted, null), ("llm", Indicted, null)], Readers(r));
    }

    [Fact]
    public void A_missing_answer_leaves_the_stage_unknown_with_no_basis()
    {
        var r = NewsStageReading.Read([Indicts], Names, [Classifier(_ => Indicted), Llm(_ => null)])!;

        Assert.Equal((Unknown, (string?)null), (r.Stage, r.Basis));
        Assert.Equal([StageVote.ReaderNoAnswer], r.ReasonCodes);
        Assert.Equal([("rules", Indicted, null), ("classifier", Indicted, null), ("llm", (LegalStage?)null, null)], Readers(r));
    }

    [Fact]
    public void Two_items_that_read_different_stages_leave_it_unknown_and_number_their_readers()
    {
        var r = NewsStageReading.Read([Indicts, Convicts], Names, [Classifier(AsRules), Llm(AsRules)])!;

        Assert.Equal((Unknown, (string?)null), (r.Stage, r.Basis));
        Assert.Equal([NewsStages.NewsItemsDiffer], r.ReasonCodes);
        Assert.Equal(
            [("rules", Indicted, 1), ("classifier", Indicted, 1), ("llm", Indicted, 1), ("rules", Convicted, 2), ("classifier", Convicted, 2), ("llm", Convicted, 2)],
            Readers(r));
        // 侵占 (breach of trust) is a predicate offence, read on the items together.
        Assert.Equal(new AmlRelevanceStated(false, true, false), r.Relevance);
    }

    [Fact]
    public void No_text_is_no_reading_and_asks_no_model()
    {
        var classifier = Classifier(_ => Indicted);
        Assert.Null(NewsStageReading.Read([], Names, [classifier, Llm(_ => Indicted)]));
        Assert.Equal(0, classifier.Calls);
    }

    [Fact]
    public void The_reading_survives_json()
    {
        var r = NewsStageReading.Read(["〔記者丙／台北報導〕張文華酒駕。", Convicts], Names, [Classifier(_ => Convicted), Llm(_ => null)])!;

        var back = JsonSerializer.Deserialize<NewsStageReading>(JsonSerializer.Serialize(r, CaseJson.Options), CaseJson.Options)!;

        Assert.Equal((r.Stage, r.Basis, r.Relevance), (back.Stage, back.Basis, back.Relevance));
        Assert.Equal([StageVote.ReadersDisagree, StageVote.ReaderNoAnswer], back.ReasonCodes);
        Assert.Equal(6, back.StageReaders!.Count);
        Assert.Equal(r.StageReaders, back.StageReaders);
        Assert.Equal(new AmlRelevanceStated(true, true, true), back.Relevance);
    }

    private static readonly SourceProfile Fraud =
        new("DJ:1", null, ["張文華", "Chang Wen-hua"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    [Fact]
    public void Conditions_from_a_reading_carried_as_json_are_the_conditions_from_the_texts()
    {
        string[] news = [Indicts, Convicts];
        var fromTexts = SourceConditions.DetermineWithNews(Fraud, false, news, stageReaders: [Classifier(AsRules), Llm(AsRules)], asOf: TestDates.AsOf);
        var json = JsonSerializer.Serialize(NewsStageReading.Read(news, Fraud.Names, [Classifier(AsRules), Llm(AsRules)]), CaseJson.Options);
        var fromReading = SourceConditions.DetermineFromReading(Fraud, false, JsonSerializer.Deserialize<NewsStageReading>(json, CaseJson.Options), asOf: TestDates.AsOf);

        Assert.Equal(6, Assert.Single(fromTexts).StageReaders!.Count);
        Assert.Equal(JsonSerializer.Serialize(fromTexts, CaseJson.Options), JsonSerializer.Serialize(fromReading, CaseJson.Options));
    }

    private static CaseInput TwoProfiles()
    {
        NewsItem Item(string id, string text) => new(id, null, "標題", "某報", new PartialDate(2026, 5, 20), text);
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], null, null, ["TW"], null, null, null, null, [], []);
        var sanction = Fraud with { ProfileKey = "DJ:2", Categories = [new SourceCategory("Sanctions Lists", "")], OfficialList = new("OFAC", "SDN List", "Active", null) };
        return new(subject, [new("張文華", "1", null, false), new("張文華", "2", null, false, new ListFlags(FlagValue.Missing, FlagValue.Missing, FlagValue.Yes))],
            new Dictionary<string, SourceProfile> { ["1"] = Fraud, ["2"] = sanction },
            new Dictionary<string, IReadOnlyList<NewsItem>> { ["1"] = [Item("1", Indicts), Item("1", Convicts)], ["2"] = [Item("2", Indicts)] }, []);
    }

    [Fact]
    public void An_analysis_given_the_readings_is_the_analysis_given_the_readers_and_asks_no_model()
    {
        var input = TwoProfiles();
        var byReaders = CaseAnalyzer.Analyze(input, TestDates.AsOf, [Classifier(AsRules), Llm(AsRules)]);
        var classifier = Classifier(AsRules);
        var readings = input.NewsByProfileId.ToDictionary(kv => kv.Key,
            kv => NewsStageReading.Read([.. kv.Value.Select(n => n.Text)], input.Profiles[kv.Key].Names, [classifier, Llm(AsRules)])!);
        var asked = classifier.Calls;

        var byReadings = CaseAnalyzer.Analyze(input, TestDates.AsOf, readings);

        Assert.Equal(3, asked);
        Assert.Equal(asked, classifier.Calls);
        Assert.Equal(6, byReaders.Hits[0].Conditions.Single(c => c.Type == ListType.AdverseMedia).StageReaders!.Count);
        Assert.Equal(JsonSerializer.Serialize(byReaders, CaseJson.Options), JsonSerializer.Serialize(byReadings, CaseJson.Options));
    }

    [Fact]
    public void An_adverse_media_profile_with_news_and_no_reading_is_refused()
    {
        var input = TwoProfiles();
        var one = new Dictionary<string, NewsStageReading> { ["1"] = NewsStageReading.Read([Indicts, Convicts], Fraud.Names, [])! };
        var e = Assert.Throws<ArgumentException>(() => CaseAnalyzer.Analyze(input, TestDates.AsOf, one));
        Assert.Equal("stageReadings", e.ParamName);
        Assert.StartsWith("A stage reading is needed for the attached news of DJ:2, which has an ADVERSE_MEDIA condition.", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_profile_without_an_adverse_media_condition_needs_no_reading_and_an_extra_reading_is_ignored()
    {
        // Profile 2 without its adverse-news flag: Sanction only, so its news is never read into a stage reading.
        var two = TwoProfiles();
        var input = two with { Rows = [two.Rows[0], two.Rows[1] with { Flags = null }] };
        var byReaders = CaseAnalyzer.Analyze(input, TestDates.AsOf, [Classifier(AsRules), Llm(AsRules)]);
        var readings = new Dictionary<string, NewsStageReading>
        {
            ["1"] = NewsStageReading.Read([Indicts, Convicts], Fraud.Names, [Classifier(AsRules), Llm(AsRules)])!,
            ["unknown"] = NewsStageReading.Read([Convicts], Fraud.Names, [])!,
        };

        var byReadings = CaseAnalyzer.Analyze(input, TestDates.AsOf, readings);

        Assert.Equal([ListType.Sanction], byReaders.Hits[1].Conditions.Select(c => c.Type));
        Assert.Equal(JsonSerializer.Serialize(byReaders, CaseJson.Options), JsonSerializer.Serialize(byReadings, CaseJson.Options));
    }

    /// <summary>
    /// Article 22 ② (#aml-relevance-of-adverse-news): UNRELATED only with a jurisdiction (allegation countries or the
    /// text's dateline), the person named in non-predicate conduct, no predicate offence in the text and no predicate
    /// risk category; otherwise, and without news, UNCERTAIN.
    /// </summary>
    [Theory]
    // countries, dateline, named in non-predicate conduct, predicate mentioned, risk category → relevance
    [InlineData(false, false, false, false, false, AmlRelevance.Uncertain)]
    [InlineData(false, false, false, false, true, AmlRelevance.Uncertain)]
    [InlineData(false, false, false, true, false, AmlRelevance.Uncertain)]
    [InlineData(false, false, false, true, true, AmlRelevance.Uncertain)]
    [InlineData(false, false, true, false, false, AmlRelevance.Uncertain)]
    [InlineData(false, false, true, false, true, AmlRelevance.Uncertain)]
    [InlineData(false, false, true, true, false, AmlRelevance.Uncertain)]
    [InlineData(false, false, true, true, true, AmlRelevance.Uncertain)]
    [InlineData(false, true, false, false, false, AmlRelevance.Uncertain)]
    [InlineData(false, true, false, false, true, AmlRelevance.Uncertain)]
    [InlineData(false, true, false, true, false, AmlRelevance.Uncertain)]
    [InlineData(false, true, false, true, true, AmlRelevance.Uncertain)]
    [InlineData(false, true, true, false, false, AmlRelevance.Unrelated)]
    [InlineData(false, true, true, false, true, AmlRelevance.Uncertain)]
    [InlineData(false, true, true, true, false, AmlRelevance.Uncertain)]
    [InlineData(false, true, true, true, true, AmlRelevance.Uncertain)]
    [InlineData(true, false, false, false, false, AmlRelevance.Uncertain)]
    [InlineData(true, false, false, false, true, AmlRelevance.Uncertain)]
    [InlineData(true, false, false, true, false, AmlRelevance.Uncertain)]
    [InlineData(true, false, false, true, true, AmlRelevance.Uncertain)]
    [InlineData(true, false, true, false, false, AmlRelevance.Unrelated)]
    [InlineData(true, false, true, false, true, AmlRelevance.Uncertain)]
    [InlineData(true, false, true, true, false, AmlRelevance.Uncertain)]
    [InlineData(true, false, true, true, true, AmlRelevance.Uncertain)]
    [InlineData(true, true, false, false, false, AmlRelevance.Uncertain)]
    [InlineData(true, true, false, false, true, AmlRelevance.Uncertain)]
    [InlineData(true, true, false, true, false, AmlRelevance.Uncertain)]
    [InlineData(true, true, false, true, true, AmlRelevance.Uncertain)]
    [InlineData(true, true, true, false, false, AmlRelevance.Unrelated)]
    [InlineData(true, true, true, false, true, AmlRelevance.Uncertain)]
    [InlineData(true, true, true, true, false, AmlRelevance.Uncertain)]
    [InlineData(true, true, true, true, true, AmlRelevance.Uncertain)]
    public void The_relevance_weighs_the_read_facts_with_the_profile(bool countries, bool dateline, bool nonPredicate, bool predicate, bool risk, AmlRelevance expected)
    {
        var p = Fraud with { AllegationCountries = countries ? ["TW"] : null };
        Assert.Equal(expected, PredicateOffences.Relevance(risk ? ["FRAUD"] : [], new AmlRelevanceStated(dateline, predicate, nonPredicate), p));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Without_news_the_relevance_is_uncertain(bool countries) =>
        Assert.Equal(AmlRelevance.Uncertain, PredicateOffences.Relevance([], null, Fraud with { AllegationCountries = countries ? ["TW"] : null }));
}
