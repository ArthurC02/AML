using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Ports;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseService))]
public sealed class PinnedReadingsTests : ServiceTestBase
{
    private sealed class PlatformPort(Func<NewsStageRequest, NewsReading> read) : INewsStageReadings
    {
        public List<NewsStageRequest> Asked { get; } = [];

        public IAsyncEnumerable<(string ReadingKey, NewsReading Reading)> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct)
        {
            Asked.AddRange(requests);
            return requests.Each(read);
        }
    }

    private readonly ManualTimeProvider _clock = new(T0);

    private CaseRuns Service(INewsStageReadings port) => TestCases.Service(_cases, _clock, TestCases.Reading(port));

    private static NewsReading Whole(NewsStageRequest request, LegalStage stage = LegalStage.Indicted) =>
        new(request.DigestOnly ? null : new NewsStageReading(stage, "TEST", [], [new(StageReaderNames.Classifier, stage, null, null)], new(false, false, false)),
            [.. request.Texts.Select(_ => new NewsDigestReading([], [], ArticleFacts: new("v1", [], [])))]);

    private static NewsReading NoAnswer(NewsStageRequest request) =>
        new(new(LegalStage.Unknown, null, [StageVote.ReaderNoAnswer], null, new(false, false, false)),
            [.. request.Texts.Select(_ => new NewsDigestReading([], [], ArticleFacts: new("v1", [], [])))]);

    private static string Json(object value) => JsonSerializer.Serialize(value, AmlJson.Options);

    private static NewsItem Article(string text, PartialDate? published = null) => new(null, "標題", "某報", published, text);

    private static string NewsFile(string text, string? date) =>
        date is null ? text : $"範例報\n100 字\n範例標題\n{date}\n範例報\n{text}\n";

    private static Dictionary<string, string> TwoProfileFiles(string newsOne, string newsTwo, string? extraName = null, string? dateOne = "2026年5月20日")
    {
        var files = ListSearchFiles.Case("張文華", tableRows: ["701", "702"]);
        files[ListSearchFiles.FileName("701")] = ListSearchFiles.Profile("701", extraName is null ? ["張文華"] : ["張文華", extraName], []);
        files[ListSearchFiles.FileName("702")] = ListSearchFiles.Profile("702", ["張文華"], []);
        files["新聞資訊1_701.txt"] = NewsFile(newsOne, dateOne);
        files["新聞資訊1_702.txt"] = NewsFile(newsTwo, "2026年5月20日");
        return files;
    }

    [Fact]
    public async Task Same_input_analysed_again_sends_no_request_and_gives_the_same_result_explanation_and_lineage()
    {
        var ct = TestContext.Current.CancellationToken;
        const string news = "檢方2024年3月5日起訴張文華。法院裁定張文華以新臺幣１０萬元交保。他遭逮捕並以２０萬元交保。";
        var files = TwoProfileFiles(news, news);
        var port = new PlatformPort(r => Whole(r) with { Digests = [.. r.Texts.Select(t => NewsDigests.ReadDigest(new(t), r.Names) with { ArticleFacts = new("v1", [], []) })] });
        var caseId = new CaseId("c-same");

        await Service(port).CreateAsync("s-same", new("e-same"), TxtCaseReader.ReadFiles(files), ct, files, caseId: caseId);
        var firstCount = port.Asked.Count;
        var stored = (await _cases.LatestInputAsync(caseId, ct))!;
        await Service(port).ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(stored), ct, stored);
        await Service(port).ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(files), ct, files);

        Assert.Equal(firstCount, port.Asked.Count);
        var revisions = (await Task.WhenAll(Enumerable.Range(1, 3).Select(n => _cases.GetAnalysisAsync(caseId, n, ct)))).Select(r => r!).ToList();
        Assert.True(revisions[0].Explanation.Alerts[0].NewsDigests[0].Events.Count >= 4);
        Assert.Single(revisions.Select(r => Json(new { r.Result, Explanation = r.Explanation with { ChangesFromPreviousRevision = null } })).Distinct());
        var file = Contracts.Cases.CaseFiles.NewsReadings.FileName;
        Assert.All(revisions, r => Assert.Equal(DocumentRecord.TextHash(stored[file]), Assert.Single(r.Lineage.InputFiles, f => f.Name == file).Sha256));
    }

    [Fact]
    public async Task Changed_text_added_name_or_changed_publication_date_is_asked_again()
    {
        var ct = TestContext.Current.CancellationToken;
        var baseFiles = TwoProfileFiles("檢方今日起訴張文華。", "警方今日約談張文華。");
        var port = new PlatformPort(r => Whole(r, r.Texts.Any(t => t.Contains("無罪", StringComparison.Ordinal)) ? LegalStage.Acquitted : LegalStage.Indicted));
        var caseId = new CaseId("c-changed");

        await Service(port).CreateAsync("s-chg", new("e-chg"), TxtCaseReader.ReadFiles(baseFiles), ct, baseFiles, caseId: caseId);
        Assert.Equal(2, port.Asked.Count);

        var changedText = TwoProfileFiles("法院判決張文華無罪確定。", "警方今日約談張文華。");
        await Service(port).ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(changedText), ct, changedText);
        Assert.Equal(3, port.Asked.Count);

        var addedName = TwoProfileFiles("法院判決張文華無罪確定。", "警方今日約談張文華。", extraName: "張阿華");
        await Service(port).ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(addedName), ct, addedName);
        Assert.Equal(4, port.Asked.Count);

        var changedDate = TwoProfileFiles("法院判決張文華無罪確定。", "警方今日約談張文華。", extraName: "張阿華", dateOne: "2026年5月21日");
        await Service(port).ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(changedDate), ct, changedDate);
        Assert.Equal(5, port.Asked.Count);
    }

    [Fact]
    public async Task Page_added_for_the_same_Profile_is_asked_again_with_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = GoldenCaseFiles.Read("GC-02");
        var port = new PlatformPort(r => Whole(r));
        var caseId = new CaseId("c-page");
        await Service(port).CreateAsync("s-pg", new("e-pg"), TxtCaseReader.ReadFiles(files), ct, files, caseId: caseId);
        var before = port.Asked.Count;

        var input = TxtCaseReader.ReadFiles(files);
        var profileId = input.NewsByProfileId.Keys.First();
        var withPage = input with { NewsByProfileId = new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(input.NewsByProfileId) { [profileId] = [.. input.NewsByProfileId[profileId], Article("法院判決張文華無罪確定。")] } };
        await Service(port).ReanalyzeAsync(caseId, withPage, ct, files);

        Assert.Equal(before + 1, port.Asked.Count);
        Assert.Contains("法院判決張文華無罪確定。", port.Asked[^1].Texts);
    }

    [Fact]
    public async Task Missing_publication_date_reuses_within_the_same_year_and_asks_again_in_the_next_year()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = TwoProfileFiles("檢方今日起訴張文華。", "警方今日約談張文華。", dateOne: null);
        var port = new PlatformPort(r => Whole(r));
        var caseId = new CaseId("c-year");
        await Service(port).CreateAsync("s-yr", new("e-yr"), TxtCaseReader.ReadFiles(files), ct, files, caseId: caseId);
        Assert.Equal(2, port.Asked.Count);

        _clock.Advance(TimeSpan.FromDays(1));
        await Service(port).ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(files), ct, files);
        Assert.Equal(2, port.Asked.Count);

        _clock.Advance(TimeSpan.FromDays(365));
        await Service(port).ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(files), ct, files);
        Assert.Equal(3, port.Asked.Count);
    }

    [Fact]
    public async Task A_missing_answer_and_news_still_to_be_read_are_not_kept_and_are_asked_again()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = TwoProfileFiles("檢方今日起訴張文華。", "警方今日約談張文華。");
        var caseId = new CaseId("c-incomplete");
        var first = new PlatformPort(r => r.ReadingKey.EndsWith("701", StringComparison.Ordinal) ? NoAnswer(r) : NewsReading.NotRead(r, UnreadNews.Pending));
        await Service(first).CreateAsync("s-inc", new("e-inc"), TxtCaseReader.ReadFiles(files), ct, files, caseId: caseId);
        Assert.DoesNotContain(Contracts.Cases.CaseFiles.NewsReadings.FileName, (await _cases.LatestInputAsync(caseId, ct))!.Keys);

        var retry = new PlatformPort(r => Whole(r));
        await Service(retry).ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(files), ct, files);
        Assert.Equal(2, retry.Asked.Count);
        Assert.Contains(Contracts.Cases.CaseFiles.NewsReadings.FileName, (await _cases.LatestInputAsync(caseId, ct))!.Keys);
    }

    [Fact]
    public async Task Removed_news_has_its_reading_dropped_from_the_new_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = TwoProfileFiles("檢方今日起訴張文華。", "警方今日約談張文華。");
        var port = new PlatformPort(r => Whole(r));
        var caseId = new CaseId("c-removed");
        await Service(port).CreateAsync("s-rem", new("e-rem"), TxtCaseReader.ReadFiles(files), ct, files, caseId: caseId);
        Assert.Equal(2, Contracts.Cases.CaseFiles.NewsReadings.In((await _cases.LatestInputAsync(caseId, ct))!)!.Count);

        var noNews = ListSearchFiles.Case("張文華");
        await Service(port).ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(noNews), ct, noNews);
        Assert.DoesNotContain(Contracts.Cases.CaseFiles.NewsReadings.FileName, (await _cases.LatestInputAsync(caseId, ct))!.Keys);
    }

    [Fact]
    public async Task Caller_sent_news_readings_file_is_never_used()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = GoldenCaseFiles.Read("GC-02");
        var request = CaseAnalyzer.NewsReadingRequests(TxtCaseReader.ReadFiles(files))[0];
        var key = Services.PublicTextReading.Stages.KeptReadings.ContentKey(request, DateOnly.FromDateTime(T0.UtcDateTime));
        files[Contracts.Cases.CaseFiles.NewsReadings.FileName] = Contracts.Cases.CaseFiles.NewsReadings.Write(
            new Dictionary<string, NewsReading> { [key] = Whole(request, LegalStage.Acquitted) });
        var port = new PlatformPort(r => Whole(r, LegalStage.Convicted));
        var caseId = new CaseId("c-forged");

        await Service(port).CreateAsync("s-fg", new("e-fg"), TxtCaseReader.ReadFiles(files), ct, files, caseId: caseId);

        Assert.NotEmpty(port.Asked);
        var stored = (await _cases.GetAnalysisAsync(caseId, 1, ct))!;
        Assert.Contains(stored.Result.Alerts.SelectMany(a => a.Conditions), c => c.LegalStage == LegalStage.Convicted);
    }

    [Fact]
    public void Malformed_news_readings_file_is_refused()
    {
        var files = GoldenCaseFiles.Read("GC-02");
        files[Contracts.Cases.CaseFiles.NewsReadings.FileName] = "{";
        Assert.Equal(Contracts.Cases.CaseFiles.NewsReadings.FileName, Assert.Throws<CaseInputException>(() => TxtCaseReader.ReadFiles(files)).File);
    }
}
