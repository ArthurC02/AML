using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Report;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

internal static class ReviewedNews
{
    public const string Name = "張文華";

    private static readonly SourceProfile Listed =
        new(ProfileKey.Of("DJ:1"), null, [Name], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    public static NewsItem Article(string text) => new("N1", "投資詐欺案", "某報", new PartialDate(2026, 5, 20), text);

    public static CaseInput Input(IReadOnlyList<SourceReference> sources, params NewsItem[] news) =>
        new(NamedOnDocument.Subject(Name), [new CandidateRow(Name, new("1"), null)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = Listed with { Sources = sources } },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>> { [new("1")] = news }, []);

    public static CaseReport Report(params NewsItem[] news) => Report(Input([], news));

    public static CaseReport Report(CaseInput input, INewsModel? model = null, IReadOnlyList<ArticleFactClaim>? claims = null)
    {
        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        var digests = CaseNews.Digests(input, model);
        if (claims is not null)
            digests = [input.NewsOf(ProfileKey.Of("DJ:1")).Zip(digests[0], (n, digest) => digest with { ArticleFacts = ArticleFacts.Read(new(n.Text, n.PublishedOn), claims, "test") }).ToList(), .. digests.Skip(1)];
        return CaseReport.Of(ReportedCase.Record(), CaseRevisions.First(analysis, ExplanationBuilder.Build(input, analysis, digests)));
    }

    public static Dictionary<string, string?> Answers(CaseReport report, string title) =>
        report.Candidates[0].Blocks.Single(b => b.Title.StartsWith(title, StringComparison.Ordinal)).Answers.ToDictionary(a => a.Number, a => a.Answer);
}
