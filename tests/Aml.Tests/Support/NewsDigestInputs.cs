using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Digest;

namespace Aml.Tests;

internal static class NewsDigestInputs
{
    internal static NewsDigest Digest(string text, params string[] names) =>
        NewsDigests.Build(new NewsItem(new("1"), "d1", "測試新聞", "某報", null, text), names.Length > 0 ? names : ["王大明"], "S2")!;
}
