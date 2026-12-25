using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Platform;

namespace Aml.Infra.PublicTextReading.Platform;

/// <summary>A documents answer read into the bank's received pages, once its shape and the page itself are checked
/// (platform-contract.md#operations).</summary>
internal static class DocumentAnswers
{
    // Never a rule: the bank sends canonical URLs only. Read strictly: a text or reading in a receipt refuses the answer.
    public static IReadOnlyList<PageReceipt> Receipts(JsonDocument answer, PageId[] pageIds)
    {
        var root = answer.RootElement;
        PlatformAnswer.RequireSchemaVersion(root, DocumentResponse.CurrentSchemaVersion);
        if (!root.TryGetProperty("pages", out var list) || list.ValueKind != JsonValueKind.Array) throw DocumentShape.Lacks("pages");
        if (list.GetArrayLength() != pageIds.Length) throw new InvalidDataException("The platform answered readUrls for another number of pages than asked.");
        foreach (var (entry, pageId) in list.EnumerateArray().Zip(pageIds)) DocumentShape.RequireReceipt(entry, pageId);
        var read = DocumentShape.Strict<ReadUrlsResponse>(answer, PlatformSubmission.ReadUrls, "pages");
        return [.. read.Pages.Select((entry, i) => entry.Receipt is { } receipt && receipt.PageId == pageIds[i]
            && PageUrl.Read(receipt.Url).Canonical == receipt.Url && PageId.Of(receipt.Url) == pageIds[i] ? receipt : throw DocumentShape.Lacks("url"))];
    }

    // Checked on the wire, then read strictly and the page itself checked. Each person's key is the bank's own, never taken
    // from the platform.
    public static PageRecord Document(JsonDocument answer, PageId pageId, Func<string, string, bool> knownCode)
    {
        DocumentShape.Shape(DocumentOf(answer), pageId, DocumentShape.Missing);
        var page = DocumentShape.Strict<DocumentResponse>(answer, "document", "document").Document ?? throw DocumentShape.Lacks("document");
        return Checked(page, pageId, "$.document", knownCode);
    }

    public static PageStatus StatusOf(JsonDocument answer, PageId pageId) => DocumentShape.Status(DocumentOf(answer), pageId);

    private static JsonElement DocumentOf(JsonDocument answer)
    {
        PlatformAnswer.RequireSchemaVersion(answer.RootElement, DocumentResponse.CurrentSchemaVersion);
        return answer.RootElement.TryGetProperty("document", out var document) && document.ValueKind == JsonValueKind.Object ? document : throw DocumentShape.Lacks("document");
    }

    public static PageRecord Checked(PageRecord page, PageId pageId, string path, Func<string, string, bool> knownCode)
    {
        if (page.PageId != pageId) throw new InvalidDataException("The platform answered with another page than the one asked for.");
        if ((PlatformAnswer.Invalid(page, path) ?? DocumentFaithfulness.Unfaithful(page, path, knownCode) ?? DocumentFaithfulness.JudgmentUnfaithful(page, path)) is { } at)
            throw new InvalidDataException($"The platform's document holds no valid value at {at}.");
        // A web page is the page of its URL, a judgment of the court's own id.
        if (PageUrl.Read(page.Url).Canonical != page.Url || (page.JudgmentId is null && PageId.Of(page.Url) != pageId)) throw DocumentShape.Lacks("url");
        if (page.JudgmentId is { } judgment && DocumentKeys.PageOf(judgment) != pageId) throw DocumentShape.Lacks("judgmentId");
        // A SHA-256 of the fetched body, as the fetcher writes it; the bank cannot recompute it, it never sees those bytes.
        if (page.ContentHash is { } hash && !(hash.Length == 64 && hash.All(char.IsAsciiHexDigitLower))) throw DocumentShape.Lacks("contentHash");
        if (!PublishedAsRead(page)) throw DocumentShape.Lacks("publishedOn");
        return page with { Persons = page.Persons?.Select((p, i) => p with { ProfileKey = ProfileKey.PagePerson(pageId, i + 1, page.JudgmentId) }).ToList() };
    }

    // As PageReadings.Published gives them: a date without its source would be weighed as a publication the platform never read.
    private static bool PublishedAsRead(PageRecord page) => page.Status == PageStatus.Read
        ? page.PublishedOnSource is { } source && (source == PublicationSource.Missing) == (page.PublishedOn is null)
            && (page.PublishedOn is not { } on || on.IsRealPublicationDate(DateOnly.FromDateTime(page.FetchedAt!.Value.UtcDateTime.AddHours(14))))
        : page.PublishedOn is null && page.PublishedOnSource is null;
}
