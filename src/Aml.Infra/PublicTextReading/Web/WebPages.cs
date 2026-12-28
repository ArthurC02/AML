using System.Security.Cryptography;
using System.Text;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Infra.PublicTextReading.Web.Html;
using Aml.Infra.PublicTextReading.Web.Pdf;
using Aml.Infra.SharedKernel.Html;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.Web;

public sealed class WebPages(PoliteFetcher fetcher) : IWebPages
{
    public Task<PageFetch> FetchAsync(Uri url, CancellationToken ct) => ReadAsync(fetcher, url, ct);

    public static async Task<PageFetch> ReadAsync(PoliteFetcher fetcher, Uri url, CancellationToken ct)
    {
        var got = await fetcher.GetAsync(url, ct).ConfigureAwait(false);
        if (got.Page is not { } page) return new(null, null, null, null, null, got.Problem, got.Retryable);
        PageText read;
        try
        {
            read = ReadBody(page.Body, page.MediaType, page.Charset);
        }
        catch (HtmlParse.ParseBudgetException)
        {
            return Refused(page, DocumentProblems.ParseOverBudget);
        }
        catch (FormatException)
        {
            return Refused(page, IsPdf(page.Body, page.MediaType) ? DocumentProblems.PdfRefused : DocumentProblems.NoMainText);
        }
        if (string.IsNullOrWhiteSpace(read.Text) || Undecoded(read.Text)) return Refused(page, DocumentProblems.NoMainText);
        if (read.Text.Length > ReadTextItem.MaxTextLength) return Refused(page, DocumentProblems.TextTooLong);
        return new(page.Url.AbsoluteUri, page.MediaType, Hash(page.Body), read.Title, read.Text, PublishedOn: read.PublishedOn, PublishedOnSource: read.PublishedOnSource, TableRows: read.TableRows);
    }

    public static PageText ReadBody(byte[] body, string mediaType, string? charset = null)
    {
        if (!IsPdf(body, mediaType)) return MainText.FromHtml(body, charset);
        var pdf = PdfText.Unwrap(PdfText.FromPdf(body));
        var (on, source) = PublishedDates.Agreed([], PublishedDates.FromText(pdf), PublishedDates.FromText(pdf, update: true));
        return new PageText(null, pdf, on, source);
    }

    private static bool IsPdf(byte[] body, string mediaType) => mediaType == "application/pdf" || body.AsSpan().StartsWith("%PDF-"u8);

    private static bool Undecoded(string text) => text.Count(c => c == Rune.ReplacementChar.Value) > text.Length * MaxUndecoded;

    private const double MaxUndecoded = 0.05;

    private static PageFetch Refused(Fetched page, string problem) => new(page.Url.AbsoluteUri, page.MediaType, Hash(page.Body), null, null, problem);

    private static string Hash(byte[] body) => Convert.ToHexStringLower(SHA256.HashData(body));
}
