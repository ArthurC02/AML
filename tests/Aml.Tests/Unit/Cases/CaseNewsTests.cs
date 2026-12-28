using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Report;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Stages;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseNews))]
public sealed class CaseNewsTests
{
    private const string Name = "Morgan Vale";
    private const string First = "Morgan Vale was investigated.";
    private const string Second = "Morgan Vale was indicted.";
    private const string Third = "Morgan Vale was acquitted.";

    [Fact]
    public void Digests_follow_alert_and_item_order_and_use_the_explanations_source_references()
    {
        var (input, analysis) = CaseWithNews();

        var digests = CaseNews.Digests(input, analysis);
        var alerts = ExplanationBuilder.Build(input, analysis, digests: digests).Alerts;

        Assert.Equal([2, 0], digests.Select(d => d.Count));
        Assert.Equal(["S3", "S4"], digests[0].Select(d => d.SourceRef));
        Assert.Equal([("S1", "P1"), ("S2", "P2"), ("S3", "N1"), ("S4", "N2"), ("S5", "DJ:9#notes")],
            alerts[0].Sources.Select(s => (s.Ref, s.Id)));
        Assert.Equal(["S3", "S4"], alerts[0].NewsDigests.Select(d => d.SourceRef));
        Assert.Empty(alerts[1].NewsDigests);
    }

    [Fact]
    public void The_model_reads_each_item_once_in_alert_order_and_the_builder_uses_its_digests()
    {
        var (input, analysis) = CaseWithNews(includeDocument: true);
        var model = new CountingModel();

        var digests = CaseNews.Digests(input, analysis, model);
        var explanation = ExplanationBuilder.Build(input, analysis, digests: digests);

        Assert.Equal([First, Second, Third], model.Texts);
        Assert.Equal([("DJ:9", 2), ("DJ:1", 0), ($"WEB:{new string('7', 64)}-1", 1)], explanation.Alerts.Select(h => (h.ProfileKey.ToString(), h.NewsDigests.Count)));
        Assert.All(explanation.Alerts.SelectMany(h => h.NewsDigests), d => Assert.Equal(model.Version, d.Model?.Version));
    }

    [Fact]
    public void A_case_with_an_event_of_nobody_settled_decides_as_the_case_without_it()
    {
        var (input, plain) = CaseWithNews();
        var items = input.NewsByProfileId.ToDictionary(n => n.Key, n => (IReadOnlyList<NewsItem>)[.. n.Value.Select(i => i with { Text = i.Text + "他遭羈押。" })]);
        var with = input with { NewsByProfileId = items };
        var analysis = CaseAnalyzer.Analyze(with, asOf: new DateOnly(2026, 11, 27));

        Assert.Contains(CaseNews.Digests(with, analysis)[0].SelectMany(d => d.Events), e => e.ActorBlank == NewsActorBlank.Unresolved);
        Assert.Equal(Decided(input, plain), Decided(with, analysis));
    }

    [Theory]
    [InlineData(UnreadNews.Pending, "尚未判讀（公開資料平台無法使用，待恢復後補讀）")]
    [InlineData(UnreadNews.WaitOver, "未判讀（公開資料平台在等待時限內無法使用，不再自動補讀）")]
    public void News_not_read_is_said_to_be_so_in_every_answer_of_the_report_and_never_as_nothing_found(UnreadNews state, string words)
    {
        var input = ReviewedNews.Input([], ReviewedNews.Article("被告張文華涉嫌詐欺，遭臺北地檢署提起公訴。"));
        var made = CaseAnalyzer.NewsReadingRequests(input).ToDictionary(r => r.ReadingKey, r => NewsReading.NotRead(r, state));
        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf, made.ToDictionary(r => r.Key, r => r.Value.Stage!), IdentityRules.Default);
        var explanation = ExplanationBuilder.Build(input, analysis, CaseNews.Digests(input, CaseAnalyzer.AlertProfiles(input), CaseNews.ReadIn(made)));

        var report = CaseReport.Of(ReportedCase.Record(), CaseRevisions.First(analysis, explanation));

        var (unread, said) = (words + "，請看原文", $"有新聞{words}，不得視為沒有負面事件");
        var news = ReviewedNews.Answers(report, "B｜");
        Assert.Equal(("報導標題「投資詐欺案」。" + unread + "。", unread, unread, unread, unread), (news["P12"], news["P13"], news["P14"], news["P15"], news["P16"]));
        var source = ReviewedNews.Answers(report, "C｜");
        Assert.Equal(($"原文已附於案件，{words}，本報告沒有引用其內文。", $"原文{words}，未能確認是否提到名單人物，請看原文。"), (source["P19"], source["P20"]));
        Assert.Contains(said, ReviewedNews.Answers(report, "E｜")["P34"], StringComparison.Ordinal);
        Assert.Contains("附加新聞未判讀（STAGE_NEWS_NOT_READ）", explanation.Alerts[0].Summary.ExternalData, StringComparison.Ordinal);
        Assert.EndsWith(words + "，不代表報導中沒有偵查、起訴、判決等事件。", explanation.Alerts[0].NewsDigests[0].Summary[^1], StringComparison.Ordinal);
    }

    private static string Decided(CaseInput input, CaseAnalysis analysis) => string.Join('|', ExplanationBuilder.Build(input, analysis).Alerts.Zip(analysis.Alerts,
        (h, a) => $"{a.PairResult} {a.Identity.Decision} {string.Join(',', a.Conditions.Select(c => $"{c.Type} {c.Status} {c.LegalStage}"))} {JsonSerializer.Serialize(h.EvidenceScore)}"));

    private static (CaseInput Input, CaseAnalysis Analysis) CaseWithNews(bool includeDocument = false)
    {
        var subject = new ScreenedSubject(SubjectRole.Customer, null, [Name], null, null, [], null, null, null, null, [], []);
        var profile = new SourceProfile(ProfileKey.Of("DJ:9"), null, [Name], [], [], [], [], [], [], [], null, [],
            [new("P1", "Profile source 1", null, null, null), new("P2", "Profile source 2", null, null, null)],
            Notes: new("No additional facts.", "profile:1", []));
        var news = new Dictionary<ProfileId, IReadOnlyList<NewsItem>>
        {
            [new("9")] = [new("N1", "First", "Test publisher", null, First), new("N2", "Second", "Test publisher", null, Second)]
        };
        var input = new CaseInput(subject, [new(Name, new("9"), null), new(Name, new("1"), null)],
            new Dictionary<ProfileId, SourceProfile> { [new("1")] = profile with { ProfileKey = ProfileKey.Of("DJ:1"), Sources = [], Notes = null }, [new("9")] = profile },
            news, [], Documents: includeDocument ? [Document()] : null);
        return (input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27)));
    }

    private static DocumentRecord Document() =>
        new(DocumentId.Parse(new string('7', 64)), "https://example.test/article", DocumentStatus.Read, DateTimeOffset.UnixEpoch, null, null, Text: Third,
            Persons: [new(ProfileKey.Of($"WEB:{new string('7', 64)}-1"), Name, [Name], [], null, [], [], null, [], null, LegalStage.Unknown, null, null, [], [], PersonReadBy.RuleRead)]);

    private sealed class CountingModel : INewsModel
    {
        public string Version => "counting";

        public List<string> Texts { get; } = [];

        public IReadOnlyList<TaggedSpan> Tag(string text)
        {
            Texts.Add(text);
            return [];
        }

        public bool EventInputFits(string form, string sentence) => true;

        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs) => [];
    }
}
