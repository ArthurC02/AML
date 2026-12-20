using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;

namespace Aml.Contracts.Cases;

// The JSON of the Case input files Core names, one class each (ListSearchJson too): their Read methods share a signature.
public static class PageSnapshotJson
{
    extension(PageSnapshots)
    {
        public static string Write(PageRecord page) => JsonSerializer.Serialize(page, AmlJson.Options);

        /// <summary>A found page's file, naming the search run that pinned it; null names none, as a file stored before.</summary>
        public static string Write(PageRecord page, SearchId? searchId)
        {
            if (searchId is not { } run) return PageSnapshots.Write(page);
            var json = JsonSerializer.SerializeToNode(page, AmlJson.Options)!.AsObject();
            json["searchId"] = run.ToString();
            return json.ToJsonString(AmlJson.Options);
        }

        /// <summary>Null for a file naming no run, a malformed one or one not an object included: never throws, so the Case
        /// reader still reports a broken file.</summary>
        public static SearchId? SearchId(string json)
        {
            try
            {
                return JsonNode.Parse(json) is JsonObject page && page["searchId"] is JsonValue id && id.TryGetValue<string>(out var searchId) ? new SearchId(searchId) : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public static PageRecord Read(string json) =>
            JsonSerializer.Deserialize<PageRecord>(json, AmlJson.Options) is { Status: PageStatus.Read, Text: not null } page
                ? page : throw new JsonException("Not a page read with its text");
    }
}

public static class RequestedPagesJson
{
    extension(RequestedPages)
    {
        public static string Write(IReadOnlyList<RequestedPage> pages) => JsonSerializer.Serialize(pages, AmlJson.Options);

        public static IReadOnlyList<RequestedPage> Read(string json) =>
            JsonSerializer.Deserialize<List<RequestedPage>>(json, AmlJson.Options) is { } pages && pages.All(p => p is not null)
                ? pages : throw new JsonException("Not the pages of a Case's URLs");

        public static IReadOnlyList<RequestedPage> In(IReadOnlyDictionary<string, string> files) =>
            files.FirstOrDefault(f => RequestedPages.IsFile(f.Key)).Value is { } json ? RequestedPages.Read(json) : [];
    }
}
