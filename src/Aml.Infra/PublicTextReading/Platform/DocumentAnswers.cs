using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Platform;

namespace Aml.Infra.PublicTextReading.Platform;

internal static class DocumentAnswers
{
    public static IReadOnlyList<DocumentReceipt> Receipts(JsonDocument answer, DocumentId[] documentIds)
    {
        var root = answer.RootElement;
        PlatformAnswer.RequireSchemaVersion(root, DocumentResponse.CurrentSchemaVersion);
        if (!root.TryGetProperty("documents", out var list) || list.ValueKind != JsonValueKind.Array) throw DocumentShape.Lacks("documents");
        if (list.GetArrayLength() != documentIds.Length) throw new InvalidDataException("The platform answered readUrls for another number of documents than asked.");
        foreach (var (entry, documentId) in list.EnumerateArray().Zip(documentIds)) DocumentShape.RequireReceipt(entry, documentId);
        var read = DocumentShape.Strict<ReadUrlsResponse>(answer, PlatformSubmission.ReadUrls, "documents");
        return [.. read.Documents.Select((entry, i) => entry.Receipt is { } receipt && receipt.DocumentId == documentIds[i]
            && PageUrl.Read(receipt.Url).Canonical == receipt.Url && DocumentId.Of(receipt.Url) == documentIds[i] ? receipt : throw DocumentShape.Lacks("url"))];
    }

    public static DocumentRecord Document(JsonDocument answer, DocumentId documentId, Func<string, string, bool> knownCode)
    {
        DocumentShape.Shape(DocumentOf(answer), documentId, DocumentShape.Missing);
        var document = DocumentShape.Strict<DocumentResponse>(answer, "document", "document").Document ?? throw DocumentShape.Lacks("document");
        return Checked(document, documentId, "$.document", knownCode);
    }

    public static DocumentStatus StatusOf(JsonDocument answer, DocumentId documentId) => DocumentShape.Status(DocumentOf(answer), documentId);

    private static JsonElement DocumentOf(JsonDocument answer)
    {
        PlatformAnswer.RequireSchemaVersion(answer.RootElement, DocumentResponse.CurrentSchemaVersion);
        return answer.RootElement.TryGetProperty("document", out var document) && document.ValueKind == JsonValueKind.Object ? document : throw DocumentShape.Lacks("document");
    }

    public static DocumentRecord Checked(DocumentRecord document, DocumentId documentId, string path, Func<string, string, bool> knownCode)
    {
        if (document.DocumentId != documentId) throw new InvalidDataException("The platform answered with another document than the one asked for.");
        if ((PlatformAnswer.Invalid(document, path) ?? DocumentFaithfulness.Unfaithful(document, path, knownCode) ?? DocumentFaithfulness.JudgmentUnfaithful(document, path)) is { } at)
            throw new InvalidDataException($"The platform's document holds no valid value at {at}.");
        if (PageUrl.Read(document.Url).Canonical != document.Url || (document.JudgmentId is null && DocumentId.Of(document.Url) != documentId)) throw DocumentShape.Lacks("url");
        if (document.JudgmentId is { } judgment && DocumentKeys.IdOf(judgment) != documentId) throw DocumentShape.Lacks("judgmentId");
        if (document.ContentHash is { } hash && !(hash.Length == 64 && hash.All(char.IsAsciiHexDigitLower))) throw DocumentShape.Lacks("contentHash");
        if (!PublishedAsRead(document)) throw DocumentShape.Lacks("publishedOn");
        return document with { Persons = document.Persons?.Select((p, i) => p with { ProfileKey = ProfileKey.DocumentPerson(documentId, i + 1, document.JudgmentId) }).ToList() };
    }

    private static bool PublishedAsRead(DocumentRecord document) => document.Status == DocumentStatus.Read
        ? document.PublishedOnSource is { } source && (source == PublicationSource.Missing) == (document.PublishedOn is null)
            && (document.PublishedOn is not { } on || on.IsRealPublicationDate(DateOnly.FromDateTime(document.FetchedAt!.Value.UtcDateTime.AddHours(14))))
        : document.PublishedOn is null && document.PublishedOnSource is null;
}
