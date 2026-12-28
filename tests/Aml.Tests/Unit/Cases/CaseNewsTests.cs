using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Documents;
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
        Assert.Equal(["S3", "S4"], alerts[0].AllNewsDigests().Select(d => d.SourceRef));
        Assert.Empty(alerts[1].AllNewsDigests());
    }

    [Fact]
    public void Rules_only_fallback_and_supplied_rules_only_digests_write_identical_explanations()
    {
        var (input, analysis) = CaseWithNews();

        var fallback = ExplanationBuilder.Build(input, analysis, digests: null);
        var supplied = ExplanationBuilder.Build(input, analysis, digests: CaseNews.Digests(input, analysis));

        Assert.Equal(JsonSerializer.Serialize(fallback, AmlJson.Options), JsonSerializer.Serialize(supplied, AmlJson.Options));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Build_rejects_too_few_or_too_many_alert_lists(bool extra)
    {
        var (input, analysis) = CaseWithNews();
        var digests = CaseNews.Digests(input, analysis);
        IReadOnlyList<IReadOnlyList<NewsDigest>> wrongCount = extra ? [.. digests, []] : [digests[0]];

        Assert.Throws<ArgumentException>("digests", () => ExplanationBuilder.Build(input, analysis, digests: wrongCount));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Build_rejects_too_few_or_too_many_digests_for_an_alert(bool extra)
    {
        var (input, analysis) = CaseWithNews();
        var digests = CaseNews.Digests(input, analysis);
        IReadOnlyList<IReadOnlyList<NewsDigest>> wrongCount = extra ? [[.. digests[0], digests[0][0]], []] : [[digests[0][0]], []];

        Assert.Throws<ArgumentException>("digests", () => ExplanationBuilder.Build(input, analysis, digests: wrongCount));
    }

    [Fact]
    public void The_model_reads_each_item_once_in_alert_order_and_the_builder_uses_its_digests()
    {
        var (input, analysis) = CaseWithNews(includeDocument: true);
        var model = new CountingModel();

        var digests = CaseNews.Digests(input, analysis, model);
        var explanation = ExplanationBuilder.Build(input, analysis, digests: digests);

        Assert.Equal([First, Second, Third], model.Texts);
        Assert.Equal([("DJ:9", 2), ("DJ:1", 0), ($"WEB:{new string('7', 64)}-1", 1)], explanation.Alerts.Select(h => (h.ProfileKey.ToString(), h.AllNewsDigests().Count())));
        Assert.All(explanation.Alerts.SelectMany(h => h.AllNewsDigests()), d => Assert.Equal(model.Version, d.Model?.Version));
    }

    private static (CaseInput Input, CaseAnalysis Analysis) CaseWithNews(bool includeDocument = false)
    {
        var subject = new ScreenedSubject(SubjectRole.Customer, null, [Name], null, null, [], null, null, null, null, [], []);
        var profile = new SourceProfile(ProfileKey.Of("DJ:9"), null, [Name], [], [], [], [], [], [], [], null, [],
            [new("P1", "Profile source 1", null, null, null), new("P2", "Profile source 2", null, null, null)],
            Notes: new("No additional facts.", "profile:1", []));
        var news = new Dictionary<ProfileId, IReadOnlyList<NewsItem>>
        {
            [new("9")] = [new(new("9"), "N1", "First", "Test publisher", null, First), new(new("9"), "N2", "Second", "Test publisher", null, Second)]
        };
        var input = new CaseInput(subject, [new(Name, new("9"), null, false), new(Name, new("1"), null, false)],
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

        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) =>
            throw new InvalidOperationException("No event questions without a tagged entity.");
    }
}
