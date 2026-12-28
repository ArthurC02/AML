using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;
using Aml.Tests.Synthetic;
using Microsoft.Extensions.DependencyInjection;
using static Aml.Tests.SplitCases;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseService))]
public sealed class PlatformSplitTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private static IStageReader[] SecondLookReaders(LegalStage stage) =>
    [
        new FakeStageReader(StageReaderNames.Classifier, stage),
        FakeStageReader.Llm(_ => Task.FromResult<StageAnswer?>(new(stage)), new(new Embedding(_ => 1f), (q, _, _) => Task.FromResult<SecondLookReply?>(
            q.Verify ? new SecondLookReply.Verification("yes", "happened", q.Passage) : new SecondLookReply.Fact("yes", q.Passage)))),
    ];

    private static async Task<bool> ReachesSecondLookAsync(SyntheticCase c, LegalStage stage)
    {
        var requests = CaseAnalyzer.StageReadingRequests(TxtCaseReader.ReadFiles(c.Files));
        var readings = await new InProcessNewsStageReadings(new(SecondLookReaders(stage), TimeProvider.System)).ReadAsync(requests, default, TestContext.Current.CancellationToken).AllAsync();
        return readings.Values.Any(r => r.Stage?.StageReaders?.Any(x => x.Reader == StageReaderNames.SecondLook) == true);
    }

    private static async Task<(IReadOnlyDictionary<string, string> Files, LegalStage Stage)> SecondLookCaseAsync()
    {
        foreach (var (stage, c) in new[] { LegalStage.Convicted, LegalStage.Indicted }.SelectMany(s => SyntheticCaseGenerator.Generate().Where(c => !c.Html).Select(c => (s, c))))
            if (await ReachesSecondLookAsync(c, stage)) return (c.Files, stage);
        throw new InvalidOperationException("No synthetic Case reaches the second look.");
    }

    private static async Task<(AnalysisRecord Split, AnalysisRecord One, int Calls)> BothAsync(IReadOnlyDictionary<string, string> files, Action<IServiceCollection> models)
    {
        await using var platform = new PlatformHost(models);
        var counted = new FailingPlatform(failures: 0, platform.Server.CreateHandler());
        await using var bank = new ApiHost();
        await using var other = new ApiHost();
        var clock = new ManualTimeProvider(T0);
        await using var split = bank.OnPlatform(counted).With(s => s.AddSingleton<TimeProvider>(clock));
        await using var one = other.With(s => models(s.AddSingleton<TimeProvider>(clock)));
        using var viaPlatform = split.CreateClient();
        var splitId = await viaPlatform.AnalysedIdAsync(viaPlatform.PostCaseAsync("s-split", files));
        using var inProcess = one.CreateClient();
        var oneId = await inProcess.AnalysedIdAsync(inProcess.PostCaseAsync("s-one", files));
        Assert.Null(split.Services.GetService<INewsModel>());
        return (await split.AnalysisAsync(splitId), await one.AnalysisAsync(oneId), counted.Calls);
    }

    private static void AssertSameAnalysis(AnalysisRecord one, AnalysisRecord split)
    {
        AssertSame(one.Result, split.Result);
        AssertSame(one.Explanation, split.Explanation);
        AssertSame(one.Quality, split.Quality);
        AssertSame(one.Lineage, split.Lineage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_Case_read_through_the_platform_stores_what_the_one_application_stores(bool secondLook)
    {
        var (files, stage) = secondLook ? await SecondLookCaseAsync() : (WithNews.Files, LegalStage.Convicted);
        IStageReader[] Readers() => secondLook ? SecondLookReaders(stage) : [new FakeStageReader(StageReaderNames.Classifier, stage), new FakeStageReader(StageReaderNames.LanguageModel, stage)];

        var (split, one, calls) = await BothAsync(files, s =>
        {
            Array.ForEach(Readers(), r => s.AddSingleton(r));
            s.AddSingleton<ArticleFactReadings>().AddSingleton<IArticleFactReader>(new FakeArticleFactReader((text, _) => [new(ArticleFactKind.DeedMethod, text.Trim()[..4])]));
        });

        Assert.Equal(1, calls);
        AssertSameAnalysis(one, split);
        Assert.Contains(split.Explanation.Alerts.SelectMany(h => h.NewsDigests), d => d.ArticleFacts is { Facts.Count: 1 });
        var readers = split.Result.Alerts.SelectMany(h => h.Conditions).SelectMany(c => c.StageReaders ?? []).Select(r => r.Reader).ToHashSet();
        Assert.Equal((true, secondLook), (readers.Contains(StageReaderNames.Classifier), readers.Contains(StageReaderNames.SecondLook)));
    }

    private static FakeNewsModel NewsModel(IEnumerable<string> names)
    {
        var all = names.Where(n => n.Length > 1).Distinct().ToList();
        return new(all.ToDictionary(n => n, _ => "PER-Suspect"), [.. all.SelectMany(n => new[] { (n, "起訴", "Indictment", 0.9f), (n, "判", "Conviction", 0.8f) })]);
    }

    private static string? IdIn(string file, string prefix) =>
        Path.GetFileNameWithoutExtension(file) is var name && name.StartsWith(prefix, StringComparison.Ordinal) ? name[prefix.Length..] : null;

    private static bool IsNews(KeyValuePair<string, string> file) => IdIn(file.Key, "新聞資訊_") is not null;

    private static Dictionary<string, string> NewsOnEveryProfile(SyntheticCase c)
    {
        var files = new Dictionary<string, string>(c.Files);
        foreach (var id in c.Files.Keys.Select(k => IdIn(k, "名單資料_")).OfType<string>()) files.TryAdd($"新聞資訊_{id}.txt", WithNews.Files.First(IsNews).Value);
        return files;
    }

    private static bool HasAReadingForItsDigestOnly(Dictionary<string, string> files) =>
        CaseAnalyzer.NewsReadingRequests(TxtCaseReader.ReadFiles(files)).Select(r => r.DigestOnly).Distinct().Count() == 2;

    private static Dictionary<string, string> Variant(string variant) => variant switch
    {
        "several-items" => new(WithNews.Files.Concat(WithNews.Files.Where(IsNews).Select(f => KeyValuePair.Create($"新聞資訊2_{IdIn(f.Key, "新聞資訊_")}.txt", f.Value)))),
        "no-news" => WithNews.Files.Where(f => !IsNews(f)).ToDictionary(),
        _ => SyntheticCaseGenerator.Generate().Where(c => !c.Html).Select(NewsOnEveryProfile).First(HasAReadingForItsDigestOnly),
    };

    [Theory]
    [InlineData("several-items", true, 1, 2)]
    [InlineData("digest-only", false, 1, 1)]
    [InlineData("digest-only", true, 1, 1)]
    [InlineData("no-news", true, 0, 0)]
    public async Task A_Case_s_digests_read_on_the_platform_store_what_the_one_application_stores(string variant, bool newsModel, int asked, int mostDigestsOfAHit)
    {
        var files = Variant(variant);
        var names = TxtCaseReader.ReadFiles(files).Profiles.Values.SelectMany(p => p.Names).ToList();

        var (split, one, calls) = await BothAsync(files, s =>
        {
            if (newsModel) s.AddSingleton<INewsModel>(NewsModel(names));
        });

        Assert.Equal(asked, calls);
        AssertSameAnalysis(one, split);
        Assert.Equal(mostDigestsOfAHit, split.Explanation.Alerts.Max(h => h.NewsDigests.Count));
        var readByModel = newsModel && asked > 0;
        Assert.Equal(readByModel, split.Explanation.Alerts.SelectMany(h => h.NewsDigests).Any(d => d.Model is not null));
        Assert.Equal(readByModel ? "ner:test ev:test" : null, split.Lineage!.NewsModelVersion);
    }
}
