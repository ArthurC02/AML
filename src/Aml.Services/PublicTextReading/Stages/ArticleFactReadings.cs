using Aml.Core.PublicTextReading.Digest;
using Aml.Core.SharedKernel;
using Aml.Services.Ports;

namespace Aml.Services.PublicTextReading.Stages;

public sealed class ArticleFactReadings(IArticleFactReader reader, TimeProvider clock, StageNoAnswerObserver? noAnswer = null)
{
    public const string ReaderName = "article-facts";

    internal long Started() => clock.GetTimestamp();

    internal async Task<ArticleFactsReading?> ReadAsync(IReadOnlyList<ReadArticle> readingsOfOne, long started, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(readingsOfOne[0].Text)) return null;
        var left = reader.Limits.Analysis - clock.GetElapsedTime(started);
        var calls = new BudgetedCalls(reader.Limits with { Analysis = left }, clock, noAnswer, ct);
        var claims = await calls.AnswerAsync(ReaderName, limit => reader.ReadAsync(ArticlePassages.Of(readingsOfOne), limit, ct)).ConfigureAwait(false);
        return claims is null ? null : Checked(readingsOfOne[0], claims);
    }

    private ArticleFactsReading Checked(ReadArticle article, IReadOnlyList<ArticleFactClaim> claims)
    {
        var reading = ArticleFacts.Read(article.News, claims, reader.Version);
        foreach (var (reason, count) in reading.Dropped) ReadingTelemetry.ArticleFactsDropped.Add(count, new KeyValuePair<string, object?>("reason", EnumCodes.Code(reason)));
        return reading;
    }
}
