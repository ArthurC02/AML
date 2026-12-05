using Aml.Core.Codes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Hosting;

/// <summary>RFC 9457 problem responses of both hosts (pipeline-api-and-batch.md#errors); every problem has a detail,
/// errors[] (what is wrong where) and fix (what to send instead), and its type is its code's catalog entry.</summary>
public static class ProblemResponses
{
    public const string InvalidRequest = "INVALID_REQUEST";
    public const string NotFound = "NOT_FOUND";
    public const string HttpError = "HTTP_ERROR";
    public const string InternalError = "INTERNAL_ERROR";

    public static string Type(string code) => $"/api/codes/{code}";

    public static string CodeOf(int status) => status switch
    {
        StatusCodes.Status400BadRequest => InvalidRequest,
        StatusCodes.Status404NotFound => NotFound,
        >= 500 => InternalError,
        _ => HttpError,
    };

    public static string Title(string code) => CodeCatalog.All[code].Name;

    public static string Fix(int status) => status switch
    {
        StatusCodes.Status400BadRequest => "Send the parameters and body the operation declares in /openapi/v1.json, with values of the declared types.",
        StatusCodes.Status404NotFound => "Check the route in /openapi/v1.json and the id, taken unchanged from the response that created or listed the resource.",
        StatusCodes.Status408RequestTimeout => "Send the whole request body without pausing; the server stops waiting for a body that arrives too slowly.",
        StatusCodes.Status429TooManyRequests => "Retry after the seconds in Retry-After: the server builds only a few workbooks at a time (Api:WorkbookConcurrency, Api:WorkbookQueue).",
        StatusCodes.Status413PayloadTooLarge => "Send fewer or smaller files per request: the request body is over the server's limit (Api:MaxRequestBytes).",
        >= 500 => "Retry later; if it persists, report the traceId of this response.",
        _ => "Use the method and content type the operation declares in /openapi/v1.json.",
    };

    public static ProblemHttpResult Of(string code, string detail, string fix, params object[] errors) =>
        Of(StatusCodes.Status400BadRequest, code, detail, fix, errors);

    public static ProblemHttpResult Of(int status, string code, string detail, string fix, params object[] errors) =>
        TypedResults.Problem(detail, type: Type(code), title: Title(code), statusCode: status,
            extensions: new Dictionary<string, object?> { ["errors"] = errors, ["fix"] = fix });

    /// <summary>A problem the framework raises (an unmatched route, a body that cannot be read or is over the limit, an
    /// unhandled exception) gets its code's type, title and catalog description, the request's method and where in errors[],
    /// and the fix of its status. Where is the request's path with <paramref name="echoPath"/>, else only the matched
    /// route's template (nothing for an unmatched route), so no part of a caller's URL comes back.</summary>
    public static IServiceCollection AddCodedProblemDetails(this IServiceCollection services, bool echoPath = true) =>
        services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
        {
            var writtenByFramework = ctx.ProblemDetails.Type is null || ctx.ProblemDetails.Type.StartsWith("https://", StringComparison.Ordinal);
            if (writtenByFramework)
            {
                var status = ctx.ProblemDetails.Status ?? ctx.HttpContext.Response.StatusCode;
                var code = CodeOf(status);
                (ctx.ProblemDetails.Type, ctx.ProblemDetails.Title) = (Type(code), Title(code));
                ctx.ProblemDetails.Detail ??= CodeCatalog.Find(code)?.Description;
                var method = ctx.HttpContext.Request.Method;
                ctx.ProblemDetails.Extensions.TryAdd("errors", echoPath
                    ? new object[] { new { method, path = ctx.HttpContext.Request.Path.Value } }
                    : [new { method, route = (ctx.HttpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText }]);
                ctx.ProblemDetails.Extensions.TryAdd("fix", Fix(status));
                if (!echoPath) ctx.ProblemDetails.Instance = null;
            }
        });
}
