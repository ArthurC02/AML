using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Pages;

namespace Aml.Contracts.Cases;

// The JSON of the Case input files Core names, one class each (ListSearchJson too): their Read methods share a signature.
public static class PageSnapshotJson
{
    extension(PageSnapshots)
    {
        public static string Write(PageRecord page) => JsonSerializer.Serialize(page, CaseJson.Options);

        /// <summary>A found page's file, naming the search run that pinned it; null names none, as a file stored before.</summary>
        public static string Write(PageRecord page, string? searchId)
        {
            if (searchId is null) return PageSnapshots.Write(page);
            var json = JsonSerializer.SerializeToNode(page, CaseJson.Options)!.AsObject();
            json["searchId"] = searchId;
            return json.ToJsonString(CaseJson.Options);
        }

        /// <summary>Null for a file naming no run, a malformed one or one not an object included: never throws, so the Case
        /// reader still reports a broken file.</summary>
        public static string? SearchId(string json)
        {
            try
            {
                return JsonNode.Parse(json) is JsonObject page && page["searchId"] is JsonValue id && id.TryGetValue<string>(out var searchId) ? searchId : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public static PageRecord Read(string json) =>
            JsonSerializer.Deserialize<PageRecord>(json, CaseJson.Options) is { Status: PageStatus.Read, Text: not null } page
                ? page : throw new JsonException("Not a page read with its text");
    }
}

public static class RequestedPagesJson
{
    extension(RequestedPages)
    {
        public static string Write(IReadOnlyList<RequestedPage> pages) => JsonSerializer.Serialize(pages, CaseJson.Options);

        public static IReadOnlyList<RequestedPage> Read(string json) =>
            JsonSerializer.Deserialize<List<RequestedPage>>(json, CaseJson.Options) is { } pages && pages.All(p => p?.PageId is not null)
                ? pages : throw new JsonException("Not the pages of a Case's URLs");

        public static IReadOnlyList<RequestedPage> In(IReadOnlyDictionary<string, string> files) =>
            files.FirstOrDefault(f => RequestedPages.IsFile(f.Key)).Value is { } json ? RequestedPages.Read(json) : [];
    }
}
