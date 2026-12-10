using Aml.Hosting;
using Aml.Services;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Api.Endpoints;

/// <summary>The bank host's problems; the shared part is <see cref="ProblemResponses"/>, the Case's <see cref="CaseProblems"/>,
/// the list's <see cref="ListProblems"/>.</summary>
internal static class Problems
{
    public const string InvalidRequest = ProblemResponses.InvalidRequest;
    public const string UnsupportedFile = "UNSUPPORTED_FILE";
    public const string PlatformUnavailableCode = "PLATFORM_UNAVAILABLE";

    public static ProblemHttpResult PlatformUnavailable() =>
        Of(StatusCodes.Status503ServiceUnavailable, PlatformUnavailableCode,
            "The public-data platform that reads the attached news and keeps the received pages could not be reached or did not answer in time; this host analysed and queued nothing.",
            "Send the same request again later; the request need not change.", new { problem = PlatformUnavailableCode });

    public static ProblemHttpResult Of(string code, string detail, string fix, params object[] errors) => ProblemResponses.Of(code, detail, fix, errors);

    public static ProblemHttpResult Of(int status, string code, string detail, string fix, params object[] errors) =>
        ProblemResponses.Of(status, code, detail, fix, errors);

    public static ProblemHttpResult? Paging(int? pageSize, string? pageToken, out int size, out (DateTimeOffset, string)? after)
    {
        size = pageSize ?? PageToken.DefaultSize;
        after = null;
        if (size is < 1 or > PageToken.MaxSize)
            return Of(InvalidRequest, $"pageSize must be 1 to {PageToken.MaxSize}.", $"Send a pageSize from 1 to {PageToken.MaxSize}, or leave it out for {PageToken.DefaultSize}.", new { parameter = "pageSize" });
        if (string.IsNullOrEmpty(pageToken)) return null;
        if (!PageToken.TryDecode(pageToken, out var key))
            return Of(InvalidRequest, "pageToken was not issued by this API.", "Send the nextPageToken of the previous page unchanged, or leave it out for the first page.", new { parameter = "pageToken" });
        after = key;
        return null;
    }
}
