using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Resilience.PublicTextReading;

[Resilience(typeof(ArticleFactReadings), typeof(AttachedNewsReadings), typeof(BudgetedCalls))]
public sealed class ArticleFactReadingsTests
{
    private const string First = "張文華今年4月在基隆市行騙。", Second = "李志明販賣毒品。";

    private static readonly IReadOnlyList<ArticleFactClaim> Claims = [new(ArticleFactKind.DeedDate, "今年4月"), new(ArticleFactKind.DeedPlace, "花蓮")];

    private readonly ManualTimeProvider _clock = new(DateTimeOffset.UnixEpoch);
    private readonly List<(string Reader, string Failure)> _missing = [];

    private static ReadArticle Article(string text) => new(new NewsText(text), [], []);

    private ArticleFactReadings Readings(FakeArticleFactReader reader) => new(reader, _clock, (name, failure, _) => _missing.Add((name, failure)));

    private async Task<List<ArticleFactsReading?>> ReadAsync(FakeArticleFactReader reader, params string[] texts)
    {
        var (readings, started, read) = (Readings(reader), _clock.GetTimestamp(), new List<ArticleFactsReading?>());
        foreach (var text in texts) read.Add(await readings.ReadAsync([Article(text)], started, TestContext.Current.CancellationToken));
        return read;
    }

    [Fact]
    public async Task An_article_two_Profiles_share_is_asked_once_for_both()
    {
        var reader = new FakeArticleFactReader((_, _) => Claims);
        var news = new AttachedNewsReadings(new([], _clock), facts: Readings(reader));

        var read = await news.ReadAsync([new("P-1", [First, Second], ["張文華"]), new("P-2", [First], ["李志明"], DigestOnly: true)], new(2026, 12, 5), [], TestContext.Current.CancellationToken)
            .Select(async ((string Key, Task<NewsReading> Reading) item, CancellationToken _) => (item.Key, Read: await item.Reading)).ToDictionaryAsync(x => x.Key, x => x.Read, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal([First, Second], reader.Calls.Select(c => c.Passages).Order(StringComparer.Ordinal));
        Assert.Equal([1, 0, 1], read["P-1"].Digests!.Concat(read["P-2"].Digests!).Select(d => d.ArticleFacts!.Facts.Count));
    }

    [Fact]
    public async Task A_blank_article_is_not_asked_and_a_claim_not_in_the_text_is_dropped_and_counted()
    {
        using var dropped = new FlowMeasurements("aml.article.facts.dropped");
        var reader = new FakeArticleFactReader((_, _) => Claims);

        var read = await ReadAsync(reader, First, Second, " ");

        Assert.Equal([First, Second], reader.Calls.Select(c => c.Passages));
        Assert.Equal([1, 0, null], read.Select(r => r?.Facts.Count));
        Assert.Equal((3L, "NOT_IN_TEXT"), (dropped.Seen.Sum(m => m.Value), dropped.Seen.Select(m => (string)m.Tags["reason"]!).Distinct().Single()));
    }

    [Theory]
    [InlineData("timeout", nameof(TimeoutException))]
    [InlineData("unreadable", nameof(InvalidDataException))]
    [InlineData("none", "no answer")]
    public async Task An_article_without_an_answer_stays_not_read_and_the_next_is_asked(string kind, string failure)
    {
        using var calls = new FlowMeasurements("aml.stage.reader.calls");
        var reader = new FakeArticleFactReader((text, _) => (text == First, kind) switch
        {
            (false, _) => [],
            (_, "timeout") => throw new TimeoutException(),
            (_, "unreadable") => throw new InvalidDataException(),
            _ => null,
        });

        var read = await ReadAsync(reader, First, Second);

        Assert.Null(read[0]);
        Assert.Empty(read[1]!.Facts);
        Assert.Equal([("article-facts", failure)], _missing);
        Assert.Equal([failure, "ANSWERED"], calls.Seen.Select(c => (string)c.Tags["outcome"]!));
    }

    [Theory]
    [InlineData(20, 60, 1)]
    [InlineData(70, 20, 1)]
    [InlineData(89, 0, 0)]
    public async Task The_stage_models_are_asked_first_and_the_articles_only_in_what_they_leave_of_the_budget(int stageSeconds, int limit, int asked)
    {
        var stage = FakeStageReader.Llm(_ =>
        {
            _clock.Advance(TimeSpan.FromSeconds(stageSeconds));
            return Task.FromResult<StageAnswer?>(new(LegalStage.Unknown));
        });
        var reader = new FakeArticleFactReader((_, _) => []);
        var news = new AttachedNewsReadings(new([stage], _clock), facts: Readings(reader));

        var read = await news.ReadAsync([new("P-1", [First], ["張文華"])], new(2026, 12, 5), [], TestContext.Current.CancellationToken)
            .Select(async ((string Key, Task<NewsReading> Reading) item, CancellationToken _) => await item.Reading).SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(Enumerable.Repeat(TimeSpan.FromSeconds(limit), asked), reader.Calls.Select(c => c.Timeout));
        Assert.Equal(asked == 1, read.Digests![0].ArticleFacts is not null);
        Assert.Equal(asked == 1 ? [] : [("article-facts", nameof(StageBudgetSpentException))], _missing);
    }

    [Fact]
    public async Task All_articles_of_an_analysis_share_the_one_budget()
    {
        var reader = new FakeArticleFactReader((_, limit) =>
        {
            _clock.Advance(limit);
            return [];
        });

        var read = await ReadAsync(reader, First, Second, "王大明。");

        Assert.Equal([60, 30], reader.Calls.Select(c => c.Timeout.TotalSeconds));
        Assert.Null(read[2]);
    }

    [Fact]
    public async Task A_cancelled_caller_ends_the_reading()
    {
        var reader = new FakeArticleFactReader((_, _) => []);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Readings(reader).ReadAsync([Article(First)], _clock.GetTimestamp(), new CancellationToken(canceled: true)));
        Assert.Empty(_missing);
    }
}
