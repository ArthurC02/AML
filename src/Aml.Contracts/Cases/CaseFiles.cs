using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.JudgmentLookups;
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

public static class JudgmentLookupJson
{
    extension(JudgmentLookupFile)
    {
        public static string Write(JudgmentLookup lookup) => JsonSerializer.Serialize(lookup, AmlJson.Options);

        public static JudgmentLookup Read(string json) =>
            JsonSerializer.Deserialize<JudgmentLookup>(json, AmlJson.Options) is { LookupId: not null, Incomplete: not null, Judgments: not null } lookup
                ? lookup : throw new JsonException("Not a Case's judgment lookup");

        public static JudgmentLookup? In(IReadOnlyDictionary<string, string> files) =>
            files.FirstOrDefault(f => JudgmentLookupFile.IsFile(f.Key)).Value is { } json ? JudgmentLookupFile.Read(json) : null;
    }
}

public static class LatestSearchJson
{
    extension(LatestSearchFile)
    {
        public static string Write(LatestSearch search) => JsonSerializer.Serialize(search, AmlJson.Options);

        public static LatestSearch Read(string json) =>
            JsonSerializer.Deserialize<LatestSearch>(json, AmlJson.Options) is { SearchId: not null, DocumentsNotRead: >= 0 } search ? search : throw new JsonException("Not a Case's latest search");

        public static LatestSearch? In(IReadOnlyDictionary<string, string> files) =>
            files.FirstOrDefault(f => LatestSearchFile.IsFile(f.Key)).Value is { } json ? LatestSearchFile.Read(json) : null;
    }
}

public static class RequestedDocumentsJson
{
    extension(RequestedDocuments)
    {
        public static string Write(IReadOnlyList<RequestedDocument> documents) => JsonSerializer.Serialize(documents, AmlJson.Options);

        public static IReadOnlyList<RequestedDocument> Read(string json) =>
            JsonSerializer.Deserialize<List<RequestedDocument>>(json, AmlJson.Options) is { } documents && documents.All(p => p is not null)
                ? documents : throw new JsonException("Not the pages of a Case's URLs");

        public static IReadOnlyList<RequestedDocument> In(IReadOnlyDictionary<string, string> files) =>
            files.FirstOrDefault(f => RequestedDocuments.IsFile(f.Key)).Value is { } json ? RequestedDocuments.Read(json) : [];
    }
}
