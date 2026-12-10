using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Pages;

namespace Aml.Contracts;

// The JSON of the Case input files Core names, one class each (ListSearchJson too): their Read methods share a signature.
public static class PageSnapshotJson
{
    extension(PageSnapshots)
    {
        /// <summary>Without the job ids, which mean something only on the host that ran it: the same reading pins the same file.</summary>
        public static string Write(PageRecord page) => JsonSerializer.Serialize(page with { JobId = null, BatchId = null }, CaseJson.Options);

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
