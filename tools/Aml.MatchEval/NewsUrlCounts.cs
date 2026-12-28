using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Documents;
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
        var totals = new Totals();
        foreach (var folder in folders)
        {
            token.ThrowIfCancellationRequested();
            totals.AddFolder(folder);
        }
        return totals.Report();
    }

    private sealed class Totals
    {
        private long cases, profiles, items, accepted, refusedOnly;
        private readonly HashSet<string> urls = new(StringComparer.Ordinal);

        internal void AddFolder(string folder)
        {
            var input = TxtCaseReader.Read(folder);
            cases++;
            var groups = input.NewsByProfileId.Values.Where(group => group.Count > 0).ToArray();
            profiles += groups.Length;
            foreach (var item in groups.SelectMany(group => group)) AddItem(item);
        }

        private void AddItem(NewsItem item)
        {
            items++;
            bool seen = false, valid = false;
            foreach (var address in Addresses(item))
            {
                seen = true;
                valid |= AddUrl(address);
            }
            if (valid) accepted++;
            else if (seen) refusedOnly++;
        }

        private bool AddUrl(string address)
        {
            if (PageUrl.Read(address).Canonical is not { } url) return false;
            urls.Add(url);
            return true;
        }

        internal object Report()
        {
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
    }

    private static IEnumerable<string> Addresses(NewsItem item)
    {
        string?[] fields = [item.Url, item.Title, item.Publisher, item.Text, item.ItemId, item.RetrievedOn];
        return from field in fields.OfType<string>()
               from match in Candidate().Matches(field)
               select Address(field, match, field == item.Url);
    }

    private static string Address(string field, Match match, bool isUrl)
    {
        var end = match.Index + match.Length;
        bool delimited = match.Index > 0 && end < field.Length && (field[match.Index - 1], field[end]) is
            ('<', '>') or ('"', '"') or ('\'', '\'');
        var value = delimited || isUrl ? match.Value : match.Value.TrimEnd('.', ',', ';', '!', '?');
        var unmatched = value.Count(c => c == ')') - value.Count(c => c == '(');
        while (!delimited && !isUrl && unmatched-- > 0 && value.EndsWith(')')) value = value[..^1];
        return value;
    }

    // Recognise explicit schemes, including non-web links so they land in the refused-only count.
    private const string Scheme = @"(?:[a-z][a-z0-9+.\-]*://|javascript:|mailto:|data:|tel:|urn:|news:|file:)";

    [GeneratedRegex(@"(?<![a-z0-9+.\-])" + Scheme + """(?:(?![),;(\[]+(?=""" + Scheme + """))[^\s<>"'。，、；！？「」『』（）【】])*""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Candidate();
}
