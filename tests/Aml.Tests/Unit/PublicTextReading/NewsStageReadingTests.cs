using System.Text.Json;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using static Aml.Core.PublicTextReading.Stages.LegalStage;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>
/// The stage reading of a Profile's attached news (NewsStageReading): read once from the texts and the Profile's names
/// (watchlist-and-adverse-information.md#three-readers, #several-news-items). Invented texts; stub models.
/// </summary>
[Unit(typeof(NewsStageReading))]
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

        var back = JsonSerializer.Deserialize<NewsStageReading>(JsonSerializer.Serialize(r, AmlJson.Options), AmlJson.Options)!;

        Assert.Equal((r.Stage, r.Basis, r.Relevance), (back.Stage, back.Basis, back.Relevance));
        Assert.Equal([StageVote.ReadersDisagree, StageVote.ReaderNoAnswer], back.ReasonCodes);
        Assert.Equal(6, back.StageReaders!.Count);
        Assert.Equal(r.StageReaders, back.StageReaders);
        Assert.Equal(new AmlRelevanceStated(true, true, true), back.Relevance);
    }
}
