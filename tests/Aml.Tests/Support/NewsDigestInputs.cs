using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests;

internal static class NewsDigestInputs
{
    internal static NewsDigest Digest(string text, params string[] names) => Digest(News(text), names.Length > 0 ? names : ["王大明"]);

    internal static NewsDigest DigestOf(NewsItem news, INewsModel? model = null, DateOnly? asOf = null) => Digest(news, ["王大明"], model, asOf);

    internal static NewsItem News(string text, PartialDate? publishedOn = null) => new(new("1"), "d1", "測試新聞", "某報", publishedOn, text);

    private static NewsDigest Digest(NewsItem news, string[] names, INewsModel? model = null, DateOnly? asOf = null) =>
        NewsDigests.Cite(news, NewsDigests.ReadDigest(new(news.Text, news.PublishedOn, asOf), names, model), "S2");
}
