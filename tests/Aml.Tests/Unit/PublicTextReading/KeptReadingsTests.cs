using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(KeptReadings))]
public class KeptReadingsTests
{
    private static readonly DateOnly Day = new(2026, 12, 28);

    private static readonly NewsStageRequest Indicted = new("P-1", ["Prosecutors indicted Chang Wen-hua."], ["Chang Wen-hua"], [new PartialDate(2026, 5, 20)]);

    private static readonly NewsStageRequest Convicted = new("P-2", ["Chang Wen-hua was convicted."], ["Chang Wen-hua"]);

    private readonly ManualTimeProvider _clock = new(new(2026, 12, 28, 0, 0, 0, TimeSpan.Zero));

    private readonly Platform _platform = new();

    private readonly KeptReadings _kept;

    public KeptReadingsTests() => _kept = new(_platform, _clock);

    private sealed class Platform : INewsStageReadings
    {
        public List<string> Asked { get; } = [];

        public Func<NewsStageRequest, NewsReading> Answer { get; set; } = _ => Whole;

        public IAsyncEnumerable<(string ReadingKey, NewsReading Reading)> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct)
        {
            Asked.AddRange(requests.Select(r => r.ReadingKey));
            return requests.Each(Answer);
        }
    }

    private static readonly NewsDigestReading WithFacts = new([], [], ArticleFacts: new("v", [], []));

    private static readonly NewsReading Whole = new(null, [WithFacts]);

    private static readonly NewsReading WithoutFacts = new(null, [WithFacts with { ArticleFacts = null }]);

    private static readonly NewsReading StageMissing = new(new NewsStageReading(LegalStage.Unknown, "STAGE_KEYWORD", ["STAGE_READER_NO_ANSWER"], null, new(false, false, false)), [WithFacts]);

    private Task<Dictionary<string, NewsReading>> ReadAsync(params NewsStageRequest[] requests) => _kept.ReadAsync(requests, Day, TestContext.Current.CancellationToken).AllAsync();

    [Fact]
    public async Task What_came_whole_before_the_read_broke_is_held_and_an_item_without_its_facts_is_asked_again()
    {
        var broken = Convicted with { ReadingKey = "P-3", DigestOnly = true };
        _platform.Answer = r => r.ReadingKey switch { "P-1" => Whole, "P-2" => WithoutFacts, _ => throw new PlatformUnavailableException("cut off") };
        await Assert.ThrowsAsync<PlatformUnavailableException>(() => ReadAsync(Indicted, Convicted, broken));
        _platform.Answer = _ => Whole;

        await ReadAsync(Indicted, Convicted, broken);

        Assert.Equal(["P-1", "P-2", "P-3", "P-2", "P-3"], _platform.Asked);
    }

    [Fact]
    public async Task The_next_analysis_of_a_Case_asks_only_for_the_news_that_was_added()
    {
        await ReadAsync(Indicted);

        var second = await ReadAsync(Indicted, Convicted);

        Assert.Equal(["P-1", "P-2"], _platform.Asked);
        Assert.Equal(["P-1", "P-2"], second.Keys.Order());
    }

    [Fact]
    public async Task The_same_news_and_names_under_another_key_are_not_asked_again()
    {
        await ReadAsync(Indicted);

        Assert.Same(Whole, (await ReadAsync(Indicted with { ReadingKey = "P-9" }))["P-9"]);
        Assert.Equal(["P-1"], _platform.Asked);
    }

    public static TheoryData<NewsStageRequest> Others =>
    [
        Indicted with { Texts = ["Prosecutors indicted Chang Wen-hua again."] },
        Indicted with { Names = ["Chang Wen-hua", "CHANG WEN HUA"] },
        Indicted with { PublishedOn = [new PartialDate(2026, 5, 21)] },
        Indicted with { PublishedOn = null },
        Indicted with { DigestOnly = true },
    ];

    [Theory]
    [MemberData(nameof(Others), DisableDiscoveryEnumeration = true)]
    public async Task Another_text_name_date_or_question_is_asked(NewsStageRequest other)
    {
        await ReadAsync(Indicted);
        await ReadAsync(other);

        Assert.Equal(["P-1", "P-1"], _platform.Asked);
    }

    [Fact]
    public async Task When_publication_date_is_missing_the_same_year_is_reused_and_the_next_year_is_asked()
    {
        await ReadAsync(Convicted);
        await _kept.ReadAsync([Convicted], Day.AddDays(1), TestContext.Current.CancellationToken).AllAsync();
        await _kept.ReadAsync([Convicted], Day.AddYears(1), TestContext.Current.CancellationToken).AllAsync();

        Assert.Equal(["P-2", "P-2"], _platform.Asked);
    }

    [Fact]
    public async Task When_publication_date_is_present_another_analysis_date_is_reused()
    {
        await ReadAsync(Indicted);
        await _kept.ReadAsync([Indicted], Day.AddYears(1), TestContext.Current.CancellationToken).AllAsync();

        Assert.Equal(["P-1"], _platform.Asked);
    }

    [Fact]
    public async Task Of_a_retry_only_the_item_with_a_missing_answer_is_asked_again()
    {
        _platform.Answer = r => r.ReadingKey == "P-2" ? StageMissing : Whole;
        await ReadAsync(Indicted, Convicted);
        await ReadAsync(Indicted, Convicted);

        Assert.Equal(["P-1", "P-2", "P-2"], _platform.Asked);
    }

    [Fact]
    public async Task An_item_without_its_facts_or_not_read_is_asked_again()
    {
        _platform.Answer = r => r.ReadingKey == "P-2" ? WithoutFacts : NewsReading.NotRead(r, UnreadNews.Pending);
        await ReadAsync(Indicted, Convicted);
        await ReadAsync(Indicted, Convicted);

        Assert.Equal(["P-1", "P-2", "P-1", "P-2"], _platform.Asked);
    }

    [Theory]
    [InlineData(59, 1)]
    [InlineData(60, 2)]
    public async Task A_reading_is_kept_for_an_hour(int minutes, int asked)
    {
        await ReadAsync(Indicted);
        _clock.Advance(TimeSpan.FromMinutes(minutes));
        await ReadAsync(Indicted);

        Assert.Equal(asked, _platform.Asked.Count);
    }
}
