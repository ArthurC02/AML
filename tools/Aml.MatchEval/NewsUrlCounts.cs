using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.Cases.Txt;

namespace Aml.MatchEval;

internal static partial class NewsUrlCounts
{
    internal static object Run(string directory, CancellationToken token)
    {
        var scan = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint };
        var folders = Directory.EnumerateFiles(directory, "案件資訊*", scan)
            .Where(path => Path.GetExtension(path).ToLowerInvariant() is ".txt" or ".htm" or ".html")
            .Select(path => Path.GetDirectoryName(path)!).Distinct(StringComparer.Ordinal);
        long cases = 0, profiles = 0, items = 0, accepted = 0, refusedOnly = 0;
        var urls = new HashSet<string>(StringComparer.Ordinal);
        foreach (var folder in folders)
        {
            token.ThrowIfCancellationRequested();
            var input = TxtCaseReader.Read(folder);
            cases++;
            foreach (var news in input.NewsByProfileId.Values.Where(group => group.Count > 0))
            {
                profiles++;
                foreach (var item in news)
                {
                    items++;
                    bool seen = false, valid = false;
                    foreach (var field in new[] { item.Url, item.Title, item.Publisher, item.Text, item.DocumentId, item.RetrievedOn })
                    {
                        if (field is null) continue;
                        foreach (Match match in Candidate().Matches(field))
                        {
                            seen = true;
                            var end = match.Index + match.Length;
                            bool delimited = match.Index > 0 && end < field.Length && (field[match.Index - 1], field[end]) is
                                ('<', '>') or ('"', '"') or ('\'', '\'');
                            var value = delimited || field == item.Url ? match.Value : match.Value.TrimEnd('.', ',', ';', '!', '?');
                            var unmatched = value.Count(c => c == ')') - value.Count(c => c == '(');
                            while (!delimited && field != item.Url && unmatched-- > 0 && value.EndsWith(')')) value = value[..^1];
                            if (PageUrl.Read(value).Canonical is not { } url) continue;
                            urls.Add(url);
                            valid = true;
                        }
                    }
                    if (valid) accepted++;
                    else if (seen) refusedOnly++;
                }
            }
        }
        var none = items - accepted - refusedOnly;
        decimal Share(long count) => items == 0 ? 0 : (decimal)count / items;
        return new
        {
            casesRead = cases,
            profilesWithNews = profiles,
            newsItems = items,
            accepted,
            refusedOnly,
            none,
            acceptedShare = Share(accepted),
            refusedOnlyShare = Share(refusedOnly),
            noneShare = Share(none),
            distinctAcceptedUrls = urls.Count
        };
    }

    // Recognise explicit schemes, including non-web links so they land in the refused-only count.
    private const string Scheme = @"(?:[a-z][a-z0-9+.\-]*://|javascript:|mailto:|data:|tel:|urn:|news:|file:)";

    [GeneratedRegex(@"(?<![a-z0-9+.\-])" + Scheme + """(?:(?![),;(\[]+(?=""" + Scheme + """))[^\s<>"'。，、；！？「」『』（）【】])*""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Candidate();
}
