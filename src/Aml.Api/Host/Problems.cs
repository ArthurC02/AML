using System.Globalization;
using Aml.Hosting.Host;
using Aml.Services.Host;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Api.Host;

internal static class Problems
{
    public const string UnsupportedFile = "UNSUPPORTED_FILE";

    public static ProblemHttpResult FilesRefused(object[] errors) =>
        new CodedProblem(StatusCodes.Status400BadRequest, UnsupportedFile, "Some files cannot be read", Uploads.FileFix).With(errors);

    public static ProblemHttpResult? View(string? view, string whole) =>
        view is null or "summary" || view == whole ? null
            : ProblemResponses.Invalid($"Unknown view '{view}'.", $"Send view={whole} or view=summary.", new { parameter = "view" });

    public static ProblemHttpResult? Paging(int? pageSize, string? pageToken, out PageAsked page)
    {
        page = new(pageSize ?? PageToken.DefaultSize, null);
        if (page.Size is < 1 or > PageToken.MaxSize)
            return ProblemResponses.Invalid($"pageSize must be 1 to {PageToken.MaxSize}.", $"Send a pageSize from 1 to {PageToken.MaxSize}, or leave it out for {PageToken.DefaultSize}.", new { parameter = "pageSize" });
        if (string.IsNullOrEmpty(pageToken)) return null;
        if (!PageToken.TryDecode(pageToken, out var key))
            return ProblemResponses.Invalid("pageToken was not issued by this API.", "Send the nextPageToken of the previous page unchanged, or leave it out for the first page.", new { parameter = "pageToken" });
        page = page with { After = key };
        return null;
    }

    public static ProblemHttpResult? Numbered(string? after, int? pageSize, out NumberedPage page)
    {
        var refused = Paging(pageSize, null, out var asked);
        var last = 0L;
        var isNumber = string.IsNullOrEmpty(after) || long.TryParse(after, NumberStyles.None, CultureInfo.InvariantCulture, out last);
        page = new(last, asked.Size);
        return refused ?? (isNumber ? null
            : ProblemResponses.Invalid("after is not where an earlier answer ended.", "Send the cursor of the last answer, or the number of its last item, or leave it out to read from the start.", new { parameter = "after" }));
    }
}
