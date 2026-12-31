using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;

namespace Aml.Contracts.Cases;

public static class DocumentSnapshotJson
{
    extension(DocumentSnapshots)
    {
        public static string Write(DocumentRecord document) => JsonSerializer.Serialize(document, AmlJson.Options);

        public static string Write(DocumentRecord document, SearchId? searchId)
        {
            if (searchId is not { } run) return DocumentSnapshots.Write(document);
            var json = JsonSerializer.SerializeToNode(document, AmlJson.Options)!.AsObject();
            json["searchId"] = run.ToString();
            return json.ToJsonString(AmlJson.Options);
        }

        public static SearchId? SearchId(string json)
        {
            try
            {
                return JsonNode.Parse(json) is JsonObject document && document["searchId"] is JsonValue id && id.TryGetValue<string>(out var searchId) ? new SearchId(searchId) : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public static DocumentRecord Read(string json) =>
            JsonSerializer.Deserialize<DocumentRecord>(json, AmlJson.Options) is { Status: DocumentStatus.Read, Text: not null } document
                ? document : throw new JsonException("Not a page read with its text");
    }
}

public sealed record CaseFile<T>(string FileName, Func<T, bool> IsWhole, string Refusal) where T : class
{
    public bool IsFile(string name) => string.Equals(ProfileFileNames.LastSegment(name), FileName, StringComparison.OrdinalIgnoreCase);

    public string Write(T content) => JsonSerializer.Serialize(content, AmlJson.Options);

    public T Read(string json) =>
        JsonSerializer.Deserialize<T>(json, AmlJson.Options) is { } content && IsWhole(content) ? content : throw new JsonException(Refusal);

    public T? In(IReadOnlyDictionary<string, string> files) => files.FirstOrDefault(f => IsFile(f.Key)).Value is { } json ? Read(json) : null;
}

public static class CaseFiles
{
    public static CaseFile<ListSearchSnapshot> ListSearch { get; } = new("名單搜尋.json", search => search.Candidates is not null, "Not a list search snapshot");

    public static CaseFile<IReadOnlyList<RequestedDocument>> RequestedDocuments { get; } =
        new("網頁網址.json", documents => documents.All(document => document is not null), "Not the pages of a Case's URLs");

    public static CaseFile<JudgmentLookup> JudgmentLookup { get; } =
        new("裁判書查詢.json", lookup => lookup is { LookupId: not null, Incomplete: not null, Judgments: not null }, "Not a Case's judgment lookup");

    public static CaseFile<LatestSearch> LatestSearch { get; } =
        new("網頁搜尋.json", search => search is { SearchId: not null, DocumentsNotRead: >= 0 }, "Not a Case's latest search");

    public static CaseFile<IReadOnlyDictionary<string, NewsReading>> NewsReadings { get; } =
        new("新聞閱讀.json", readings => readings.Values.All(reading => reading is not null), "Not a Case's news readings");
}
