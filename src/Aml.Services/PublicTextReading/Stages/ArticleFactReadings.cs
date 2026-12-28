using Aml.Core.PublicTextReading.Digest;
using Aml.Core.SharedKernel;
using Aml.Services.Ports;

namespace Aml.Services.PublicTextReading.Stages;

public sealed class ArticleFactReadings(IArticleFactReader reader, TimeProvider clock, StageNoAnswerObserver? noAnswer = null)
{
    public const string ReaderName = "article-facts";

    internal long Started() => clock.GetTimestamp();

    internal async Task<IReadOnlyList<ArticleFactsReading?>> ReadAsync(IReadOnlyList<ReadArticle?> articles, long started, CancellationToken ct)
    {
        var left = reader.Limits.Analysis - clock.GetElapsedTime(started);
        var calls = new BudgetedCalls(reader.Limits with { Analysis = left }, clock, noAnswer, ct);
        var asked = articles.OfType<ReadArticle>().Where(a => !string.IsNullOrWhiteSpace(a.Text)).ToList();
        var answers = new Dictionary<string, IReadOnlyList<ArticleFactClaim>?>(StringComparer.Ordinal);
        foreach (var same in asked.GroupBy(a => a.Text, StringComparer.Ordinal))
            answers[same.Key] = await calls.AnswerAsync(ReaderName, limit => reader.ReadAsync(ArticlePassages.Of([.. same]), limit, ct)).ConfigureAwait(false);
        var read = asked.DistinctBy(a => a.Text).Where(a => answers[a.Text] is not null).ToDictionary(a => a.Text, a => Checked(a, answers[a.Text]!), StringComparer.Ordinal);
        return [.. articles.Select(a => a is null ? null : read.GetValueOrDefault(a.Text))];
    }

    private ArticleFactsReading Checked(ReadArticle article, IReadOnlyList<ArticleFactClaim> claims)
    {
        var reading = ArticleFacts.Read(article.News, claims, reader.Version);
        foreach (var (reason, count) in reading.Dropped) ReadingTelemetry.ArticleFactsDropped.Add(count, new KeyValuePair<string, object?>("reason", EnumCodes.Code(reason)));
        return reading;
    }
}
