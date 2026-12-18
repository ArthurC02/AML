using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using static Aml.Core.PublicTextReading.Stages.LegalStage;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// The adverse-media condition with the stage models beside the rules (watchlist-and-adverse-information.md#three-readers):
/// the stage, its basis, the readers recorded and the indicator of a missing answer. The vote's table itself: Unit/PublicTextReading.
/// </summary>
[Unit(typeof(SourceConditions))]
public class StageVoteConditionTests
{
    private const string News = "王大同涉嫌詐欺，檢方今日起訴張文華。";

    private sealed class Reader(string name, StageAnswer? answer) : IStageReader
    {
        public string Name => name;
        public int Calls { get; private set; }

        public StageAnswer? Read(string text, IReadOnlyList<string> names) { Calls++; return answer; }
    }

    private static readonly SourceProfile Person =
        new(ProfileKey.Of("DJ:1"), null, ["張文華"], [], [], [], [new("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static SourceCondition Adverse(string? news, params IStageReader[] readers) =>
        Assert.Single(SourceConditions.Determine(Person, false, news, TestDates.AsOf, stageReaders: readers), c => c.Type == ListType.AdverseMedia);

    [Fact]
    public void Without_stage_models_the_condition_is_the_rules_alone()
    {
        var c = Adverse(News);
        Assert.Equal((Indicted, StageBasis.Keyword), (c.LegalStage, c.LegalStageBasis));
        Assert.Null(c.StageReaders);
        Assert.Empty(c.ReasonCodes);
    }

    private sealed class Throwing(string name, Exception e) : IStageReader
    {
        public string Name => name;
        public StageAnswer? Read(string text, IReadOnlyList<string> names) => throw e;
    }

    // A model fails by answering nothing or by throwing (a timeout is a cancellation); either way its answer is missing
    // (docs/decisions.md#sources-and-list-types): it is listed without a stage, the stage is UNKNOWN without a basis, and the condition carries the indicator.
    // The classifier answers (here differing from the rules), fails too, or is not configured (the llm the only model).
    [Theory]
    [InlineData("null", "fails")]
    [InlineData("throw", "fails")]
    [InlineData("timeout", "fails")]
    [InlineData("null", "answers")]
    [InlineData("throw", "answers")]
    [InlineData("timeout", "answers")]
    [InlineData("null", "absent")]
    [InlineData("timeout", "absent")]
    public void A_model_that_does_not_answer_is_named_without_a_stage_and_the_stage_is_unknown(string failure, string classifier)
    {
        IStageReader Failing(string name) => failure switch
        {
            "throw" => new Throwing(name, new InvalidOperationException("model failed")),
            "timeout" => new Throwing(name, new TaskCanceledException("model timed out")),
            _ => new Reader(name, null),
        };
        IStageReader[] models = classifier switch
        {
            "answers" => [new Reader("classifier", new(Convicted)), Failing("llm")],
            "fails" => [Failing("classifier"), Failing("llm")],
            _ => [Failing("llm")],
        };
        var c = Adverse(News, models);
        Assert.Equal((Unknown, (string?)null), (c.LegalStage, c.LegalStageBasis));
        StageReaderResult[] readers = classifier switch
        {
            "answers" => [new("rules", Indicted, StageBasis.Keyword), new("classifier", Convicted), new("llm", null)],
            "fails" => [new("rules", Indicted, StageBasis.Keyword), new("classifier", null), new("llm", null)],
            _ => [new("rules", Indicted, StageBasis.Keyword), new("llm", null)],
        };
        Assert.Equal(readers, c.StageReaders!);
        Assert.Equal(classifier == "answers" ? [StageVote.ReadersDisagree, StageVote.ReaderNoAnswer] : [StageVote.ReaderNoAnswer], c.ReasonCodes);
    }

    // Configured on purpose with one model that answers: the rules' stage stands and a difference orders review.
    [Fact]
    public void One_configured_model_that_answers_leaves_the_rules_stage()
    {
        var c = Adverse(News, new Reader("llm", new(Convicted)));
        Assert.Equal((Indicted, StageBasis.Keyword), (c.LegalStage, c.LegalStageBasis));
        Assert.Equal([StageVote.ReadersDisagree], c.ReasonCodes);
    }

    [Fact]
    public void Every_reader_is_recorded_with_the_quote_and_whether_the_text_holds_it()
    {
        var c = Adverse(News, new Reader("classifier", new(Convicted)), new Reader("llm", new(Alleged, "檢方 今日起訴")));
        Assert.Equal((Unknown, StageBasis.VoteSplit), (c.LegalStage, c.LegalStageBasis));
        Assert.Equal([StageVote.ReadersDisagree], c.ReasonCodes);
        Assert.Equal([new("rules", Indicted, StageBasis.Keyword), new("classifier", Convicted), new StageReaderResult("llm", Alleged, Quote: "檢方 今日起訴", QuoteInText: true)],
            c.StageReaders!);
        // Without whitespace the quote is in the text or it is not; an empty quote is none.
        Assert.False(Adverse(News, new Reader("llm", new(Indicted, "檢方明日起訴"))).StageReaders![1].QuoteInText);
        Assert.Equal(new StageReaderResult("llm", Indicted), Adverse(News, new Reader("llm", new(Indicted, ""))).StageReaders![1]);
    }

    // A model may quote a full-width letter or digit or a compatibility ideograph in either form: the quote and the text are
    // compared through the reading fold (李 U+F9E1 is the compatibility form of 李); the quote is kept as the model wrote it.
    [Theory]
    [InlineData("檢方今日起訴Chang Wen-hua。", "起訴Ｃｈａｎｇ Ｗｅｎ-ｈｕａ")]
    [InlineData("檢方今日起訴Ｃｈａｎｇ Ｗｅｎ-ｈｕａ。", "起訴Chang Wen-hua")]
    [InlineData("檢方今日起訴李小明。", "起訴\U0000F9E1小明")]
    [InlineData("檢方今日起訴\U0000F9E1小明。", "起訴李小明")]
    public void A_quote_in_either_form_of_the_reading_fold_is_in_the_text(string news, string quote)
    {
        var llm = Assert.Single(Adverse(news, new Reader("llm", new(Indicted, quote))).StageReaders!, r => r.Reader == "llm");
        Assert.Equal((quote, (bool?)true), (llm.Quote, llm.QuoteInText));
    }

    [Fact]
    public void Without_news_no_model_is_asked()
    {
        var reader = new Reader("llm", new(Convicted));
        var c = Adverse(null, reader);
        Assert.Equal((Unknown, null, 0), (c.LegalStage, c.LegalStageBasis, reader.Calls));
        Assert.Null(c.StageReaders);
    }
}
