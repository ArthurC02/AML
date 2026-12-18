using System.Security.Cryptography;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Infra.PublicTextReading.Web.Html;
using Aml.Infra.PublicTextReading.Web.Pdf;
using Aml.Infra.SharedKernel.Html;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.Web;

/// <summary>A received URL's page as text (external-sources.md#common-path): fetched politely through the guard, HTML by <see cref="MainText"/>, PDF by <see cref="PdfText"/> then unwrapped.</summary>
public sealed class WebPages(PoliteFetcher fetcher) : IPublicPages
{
    public Task<PageFetch> FetchAsync(Uri url, CancellationToken ct) => ReadAsync(fetcher, url, ct);

    public static async Task<PageFetch> ReadAsync(PoliteFetcher fetcher, Uri url, CancellationToken ct)
    {
        var got = await fetcher.GetAsync(url, ct).ConfigureAwait(false);
        if (got.Page is not { } page) return new(null, null, null, null, null, got.Problem, got.Transient);
        PageText read;
        try
        {
            read = ReadBody(page.Body, page.MediaType);
        }
        catch (HtmlParse.ParseBudgetException)
        {
            return Refused(page, PageProblems.ParseOverBudget);
        }
        catch (FormatException)
        {
            return Refused(page, page.MediaType == "application/pdf" ? PageProblems.PdfRefused : PageProblems.NoMainText);
        }
        // ponytail: one page at a time, so a site's letterhead (RepeatedLines) is not stripped; it needs the site's other documents.
        // A text longer than readText reads would be refused by the bank host from the platform: refused here, in either mode.
        return string.IsNullOrWhiteSpace(read.Text) ? Refused(page, PageProblems.NoMainText)
            : read.Text.Length > ReadTextItem.MaxTextLength ? Refused(page, PageProblems.TextTooLong)
            : new(page.Url.AbsoluteUri, page.MediaType, Hash(page.Body), read.Title, read.Text, PublishedOn: read.PublishedOn, PublishedOnSource: read.PublishedOnSource, TableRows: read.TableRows);
    }

    /// <summary>Extracts text from fetched bytes. Offline evaluation uses the same extraction on archived pages.</summary>
    public static PageText ReadBody(byte[] body, string mediaType)
    {
        if (mediaType != "application/pdf") return MainText.FromHtml(body);
        var pdf = PdfText.Unwrap(PdfText.FromPdf(body));
        var (on, source) = PublishedDates.Agreed([], PublishedDates.FromText(pdf), PublishedDates.FromText(pdf, update: true));
        return new PageText(null, pdf, on, source);
    }

    private static PageFetch Refused(Fetched page, string problem) => new(page.Url.AbsoluteUri, page.MediaType, Hash(page.Body), null, null, problem);

    private static string Hash(byte[] body) => Convert.ToHexStringLower(SHA256.HashData(body));
}
