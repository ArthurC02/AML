using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Services.Ports;
using static Aml.Core.PublicTextReading.Stages.LegalStage;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(SourceConditions), Rule = "screening-and-sources.md#the-vote-of-three-readers")]
public class StageVoteConditionTests
{
    private const string News = "王大同涉嫌詐欺，檢方今日起訴張文華。";

    private static FakeStageReader Reader(string name, LegalStage? stage, string? quote = null) => new(name, _ => stage is { } s ? new StageAnswer(s, quote) : null);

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

    private static FakeStageReader Failing(string name, string failure) => new(name, _ => failure switch
    {
        "throw" => throw new InvalidOperationException("model failed"),
        "timeout" => throw new TaskCanceledException("model timed out"),
        _ => Task.FromResult<StageAnswer?>(null),
    });

    [Theory]
    [InlineData("throw", "fails")]
    [InlineData("timeout", "answers")]
    [InlineData("null", "absent")]
    public void A_model_that_does_not_answer_is_named_without_a_stage_and_the_stage_is_unknown(string failure, string classifier)
    {
        IStageReader[] models = classifier switch
        {
            "answers" => [Reader("classifier", Convicted), Failing("llm", failure)],
            "fails" => [Failing("classifier", failure), Failing("llm", failure)],
            _ => [Failing("llm", failure)],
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

    [Fact]
    public void One_configured_model_that_answers_leaves_the_rules_stage()
    {
        var c = Adverse(News, Reader("llm", Convicted));
        Assert.Equal((Indicted, StageBasis.Keyword), (c.LegalStage, c.LegalStageBasis));
        Assert.Equal([StageVote.ReadersDisagree], c.ReasonCodes);
    }

    [Fact]
    public void Every_reader_is_recorded_with_the_quote_and_whether_the_text_holds_it()
    {
        var c = Adverse(News, Reader("classifier", Convicted), Reader("llm", Alleged, "檢方 今日起訴"));
        Assert.Equal((Unknown, StageBasis.VoteSplit), (c.LegalStage, c.LegalStageBasis));
        Assert.Equal([StageVote.ReadersDisagree], c.ReasonCodes);
        Assert.Equal([new("rules", Indicted, StageBasis.Keyword), new("classifier", Convicted), new StageReaderResult("llm", Alleged, Quote: "檢方 今日起訴", QuoteInText: true)],
            c.StageReaders!);
        Assert.False(Adverse(News, Reader("llm", Indicted, "檢方明日起訴")).StageReaders![1].QuoteInText);
        Assert.True(Adverse(News, Reader("llm", Indicted, "檢方…起訴")).StageReaders![1].QuoteInText);
        Assert.False(Adverse(News, Reader("llm", Indicted, "檢方…不起訴")).StageReaders![1].QuoteInText);
        Assert.Equal(new StageReaderResult("llm", Indicted), Adverse(News, Reader("llm", Indicted, "")).StageReaders![1]);
    }

    [Theory]
    [InlineData("檢方今日起訴Chang Wen-hua。", "起訴Ｃｈａｎｇ Ｗｅｎ-ｈｕａ")]
    [InlineData("檢方今日起訴\U0000F9E1小明。", "起訴李小明")]
    public void A_quote_in_either_form_of_the_reading_fold_is_in_the_text(string news, string quote)
    {
        var llm = Assert.Single(Adverse(news, Reader("llm", Indicted, quote)).StageReaders!, r => r.Reader == "llm");
        Assert.Equal((quote, (bool?)true), (llm.Quote, llm.QuoteInText));
    }

    [Fact]
    public void Without_news_the_stage_is_unknown_and_no_reader_is_named()
    {
        var c = Adverse(null);
        Assert.Equal((Unknown, null), (c.LegalStage, c.LegalStageBasis));
        Assert.Null(c.StageReaders);
    }
}
