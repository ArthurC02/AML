using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Infra.PublicTextReading.Platform;

internal static class DocumentAnswers
{
    public static IReadOnlyList<DocumentReceipt> Receipts(ReadUrlsResponse answer, DocumentId[] documentIds)
    {
        if (answer.Documents.Count != documentIds.Length) throw new PlatformUnavailableException("The platform answered readUrls for another number of documents than asked.");
        return [.. answer.Documents.Zip(documentIds, Receipt)];
    }

    private static DocumentReceipt Receipt(ReceivedUrl entry, DocumentId documentId)
    {
        if (entry.Rule is not null) throw new PlatformUnavailableException("The platform answered a rule for a URL sent canonical.");
        var receipt = entry.Receipt ?? throw Lacks("receipt");
        RequireAsked(receipt.DocumentId, documentId);
        if (Unsettled(receipt.Status, receipt.FetchedAt, receipt.Problem) is { } field) throw Lacks(field);
        return IsAddressOf(receipt.Url, documentId) ? receipt : throw Lacks("url");
    }

    public static DocumentRecord Checked(DocumentRecord document, DocumentId documentId, Func<string, string, bool> knownCode)
    {
        RequireAsked(document.DocumentId, documentId);
        if (Lacking(document, documentId) is { } field) throw Lacks(field);
        if (new DocumentFaithfulness(document, knownCode).Unfaithful() is { } at) throw new PlatformUnavailableException($"The platform's document holds no valid value at {at}.");
        return document with { Persons = document.Persons?.Select((p, i) => p with { ProfileKey = ProfileKey.DocumentPerson(documentId, i + 1, document.JudgmentId) }).ToList() };
    }

    private static string? Lacking(DocumentRecord document, DocumentId documentId)
    {
        if ((Unsettled(document.Status, document.FetchedAt, document.Problem) ?? Unread(document)) is { } field) return field;
        if (document.JudgmentId is { } judgment && DocumentKeys.IdOf(judgment) != documentId) return "judgmentId";
        if (document.JudgmentId is null ? !IsAddressOf(document.Url, documentId) : !IsCanonical(document.Url)) return "url";
        if (document.ContentHash is { } hash && !(hash.Length == 64 && hash.All(char.IsAsciiHexDigitLower))) return "contentHash";
        return PublishedAsRead(document) ? null : "publishedOn";
    }

    private static string? Unsettled(DocumentStatus status, DateTimeOffset? fetchedAt, string? problem)
    {
        if (status == DocumentStatus.Pending) return null;
        if (fetchedAt is null) return "fetchedAt";
        return status == DocumentStatus.Read || problem is not null ? null : "problem";
    }

    private static string? Unread(DocumentRecord document) => document switch
    {
        { Status: not DocumentStatus.Read } => null,
        { Text: null } => "text",
        { ContentHash: null } => "contentHash",
        { Persons: null } => "persons",
        _ => null,
    };

    private static bool PublishedAsRead(DocumentRecord document) => document.Status == DocumentStatus.Read
        ? document.PublishedOnSource is { } source && (source == PublicationSource.Missing) == (document.PublishedOn is null)
            && (document.PublishedOn is not { } on || on.IsRealPublicationDate(DateOnly.FromDateTime(document.FetchedAt!.Value.UtcDateTime.AddHours(14))))
        : document.PublishedOn is null && document.PublishedOnSource is null;

    private static bool IsCanonical(string url) => PageUrl.Read(url).Canonical == url;

    private static bool IsAddressOf(string url, DocumentId documentId) => IsCanonical(url) && DocumentId.Of(url) == documentId;

    private static void RequireAsked(DocumentId answered, DocumentId asked)
    {
        if (answered != asked) throw new PlatformUnavailableException("The platform answered with another document than the one asked for.");
    }

    private static PlatformUnavailableException Lacks(string field) => new($"The platform's document lacks a valid {field}.");
}
