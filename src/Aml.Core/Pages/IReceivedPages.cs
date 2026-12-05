namespace Aml.Core.Pages;

/// <summary>
/// Where the bank side takes received pages (external-sources.md#received-url-source-2, platform-contract.md): a canonical URL
/// submitted, a page asked for by its id. In the one-application mode the bank host fetches and reads the page itself
/// (Services.PageService); with Platform:Url set the platform does, and the bank only asks (Infra.Platform.PlatformDocuments).
/// It lives with the page records it answers, as <c>Screening.INewsStageReadings</c> lives with the readings, not under
/// <c>Ports</c>: it is no store of the bank's, but the source of a page, whichever host keeps it.
/// </summary>
public interface IReceivedPages
{
    /// <summary>The page as stored when its outcome is known (Queued false); else the page queued, or already queued today, for a
    /// fetch and still PENDING (Queued true). Queued is true only with a PENDING page.</summary>
    Task<(PageRecord Page, bool Queued)> SubmitAsync(string canonicalUrl, CancellationToken ct);

    /// <summary>The page, or null when no page has that id.</summary>
    Task<PageRecord?> GetAsync(string pageId, CancellationToken ct);

    /// <summary>The pages of one request (the pages one Case or one batch submission names), in the order given, each null when
    /// no page has that id: read one after another as one operation, under one overall bound where the pages are remote.</summary>
    Task<IReadOnlyList<PageRecord?>> GetAllAsync(IReadOnlyList<string> pageIds, CancellationToken ct);
}
