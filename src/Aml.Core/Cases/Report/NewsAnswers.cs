using Aml.Core.Cases.Explanation;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Digest.Statements;
using static Aml.Core.Cases.Report.NewsAnswerWords;
using static Aml.Core.SharedKernel.Phrasing;

namespace Aml.Core.Cases.Report;

internal static class NewsAnswers
{
    public static IEnumerable<ReviewBlock> Of(AlertExplanation alert) => alert.NewsDigests.Select((digest, i) => Block(i + 1, CitedSource.Of(alert, digest), digest));

    private static ReviewBlock Block(int number, CitedSource source, NewsDigest digest)
    {
        var firm = source.Alert.ProfileKey.IsDocumentFirm;
        var untold = firm ? FirmNotRead : NewsNotRead(digest.NotRead);
        var article = new ArticleStatement(digest);
        return new(NewsAnswerWords.Block(number), "1B",
        [
            new("P10", Medium, source.Medium()),
            new("P11", PublishedOn, source.Source.PublishedOn is { } date ? Published(date) : NoPublicationDate),
            new("P12", Gist, untold is null ? article.Gist(source.Title, source.Cite) : NewsSummaryWords.Titled(source.Title) + Sentence(untold)),
            new("P13", Parties, firm ? FirmOfTheList(source.Alert.ProfileName) : untold ?? article.Parties()),
            new("P14", Offences, untold ?? article.Offences(source.Title)),
            new("P15", Place, untold ?? article.Place()),
            new("P16", Happened, untold ?? article.Dates()),
        ]);
    }
}
