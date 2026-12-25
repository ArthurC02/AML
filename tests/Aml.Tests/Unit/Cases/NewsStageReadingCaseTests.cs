using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Core.PublicTextReading.Stages.LegalStage;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// Source conditions and an analysis decided from a stage reading of a Profile's attached news, and the AML relevance it
/// weighs (watchlist-and-adverse-information.md#three-readers, #aml-relevance-of-adverse-news). Invented texts; stub models.
/// </summary>
[Unit(typeof(SourceConditions), typeof(CaseAnalyzer))]
public class NewsStageReadingCaseTests
{
    private const string Indicts = "檢方今日起訴張文華。";
    private const string Convicts = "臺北地方法院今天依業務侵占罪判處張文華有期徒刑一年。";

    private sealed class Model(string name, Func<string, LegalStage?> stage) : IStageReader
    {
        public string Name => name;
        public StageAnswer? Read(string text, IReadOnlyList<string> names) => stage(text) is { } s ? new(s) : null;
    }

    private static Model Classifier(Func<string, LegalStage?> stage) => new(StageReaderNames.Classifier, stage);
    private static Model Llm(Func<string, LegalStage?> stage) => new(StageReaderNames.LanguageModel, stage);

    // Each model reads what the rules read: indicted in Indicts, convicted in Convicts.
    private static LegalStage? AsRules(string text) => text.Contains("判處", StringComparison.Ordinal) ? Convicted : Indicted;

    private static readonly SourceProfile Fraud =
        new(ProfileKey.Of("DJ:1"), null, ["張文華", "Chang Wen-hua"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    [Fact]
    public void Conditions_from_a_reading_carried_as_json_are_the_conditions_from_the_reading()
    {
        var reading = NewsStageReading.Read([Indicts, Convicts], Fraud.Names, [Classifier(AsRules), Llm(AsRules)]);
        var carried = JsonSerializer.Deserialize<NewsStageReading>(JsonSerializer.Serialize(reading, AmlJson.Options), AmlJson.Options);
        var (from, fromCarried) = (SourceConditions.Determine(Fraud, false, reading, TestDates.AsOf), SourceConditions.Determine(Fraud, false, carried, TestDates.AsOf));

        Assert.Equal(6, Assert.Single(from).StageReaders!.Count);
        Assert.Equal(JsonSerializer.Serialize(from, AmlJson.Options), JsonSerializer.Serialize(fromCarried, AmlJson.Options));
    }

    private static CaseInput TwoProfiles()
    {
        NewsItem Item(string id, string text) => new(new(id), null, "標題", "某報", new PartialDate(2026, 5, 20), text);
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], null, null, ["TW"], null, null, null, null, [], []);
        var sanction = Fraud with { ProfileKey = ProfileKey.Of("DJ:2"), Categories = [new SourceCategory("Sanctions Lists", "")], OfficialList = new("OFAC", "SDN List", "Active", null) };
        return new(subject, [new("張文華", new("1"), null, false), new("張文華", new("2"), null, false, new ListFlags(FlagValue.Missing, FlagValue.Missing, FlagValue.Yes))],
            new Dictionary<ProfileId, SourceProfile> { [new("1")] = Fraud, [new("2")] = sanction },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>> { [new("1")] = [Item("1", Indicts), Item("1", Convicts)], [new("2")] = [Item("2", Indicts)] }, []);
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
        Assert.Equal(JsonSerializer.Serialize(byReaders, AmlJson.Options), JsonSerializer.Serialize(byReadings, AmlJson.Options));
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
