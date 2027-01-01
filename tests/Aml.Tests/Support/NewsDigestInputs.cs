using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests;

internal static class NewsDigestInputs
{
    internal static NewsDigest Digest(string text, params string[] names) => Digest(News(text), names.Length > 0 ? names : ["王大明"]);

    internal static NewsDigest DigestOf(NewsItem news, INewsModel? model = null, DateOnly? asOf = null) => Digest(news, ["王大明"], model, asOf);

    internal static NewsItem News(string text, PartialDate? publishedOn = null) => new("d1", "測試新聞", "某報", publishedOn, text);

    internal static string Row(NewsEvent e) => $"{e.Actor} {e.Type} {e.Certainty} {e.Amount}";

    internal static IEnumerable<string> Custody(string text) =>
        Digest(text).Events.Select(e => $"{e.Type} {string.Join(',', e.ProcedureStates ?? [])} {e.Actor ?? "?"}");

    internal static IEnumerable<(string News, string Profile, string Expected)> Named((string A, string B)[] pairs, string news, string expected) =>
        from pair in pairs
        from profile in new[] { "", pair.A, pair.B }
        select (news.Replace("A", pair.A).Replace("B", pair.B), profile, expected.Replace("A ", pair.A + " ").Replace("B ", pair.B + " "));

    private static NewsDigest Digest(NewsItem news, string[] names, INewsModel? model = null, DateOnly? asOf = null) =>
        NewsDigests.ReadDigest(new(news.Text, news.PublishedOn, asOf), names, model).Cite(news, "S2");
}
