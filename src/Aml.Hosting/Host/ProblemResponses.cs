using System.Text.Json;
using Aml.Core.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.Host;

/// <summary>A code's name and description; null for a code the host does not know.</summary>
public delegate (string Name, string Description)? ProblemCodeTexts(string code);

/// <summary>RFC 9457 problem responses of both hosts (pipeline-api-and-batch.md#errors); every problem has a detail,
/// errors[] (what is wrong where) and fix (what to send instead), its type names its code's catalog entry, and its title is
/// the code's name in the texts its host composes.</summary>
public static partial class ProblemResponses
{
    public const string InvalidRequest = ProblemCodes.InvalidRequest;
    public const string NotFound = ProblemCodes.NotFound;
    public const string HttpError = ProblemCodes.HttpError;
    public const string InternalError = ProblemCodes.InternalError;

    private const string TypePrefix = BusinessApi.Root + "/codes/";

    public static string Type(string code) => TypePrefix + code;

    public static string CodeOf(int status) => status switch
    {
        StatusCodes.Status400BadRequest => InvalidRequest,
        StatusCodes.Status404NotFound => NotFound,
        >= 500 => InternalError,
        _ => HttpError,
    };

    public static string Fix(int status) => status switch
    {
        StatusCodes.Status400BadRequest => "Send the parameters and body the operation declares in /openapi/v1.json, with values of the declared types.",
        StatusCodes.Status404NotFound => "Check the route in /openapi/v1.json and the id, taken unchanged from the response that created or listed the resource.",
        StatusCodes.Status408RequestTimeout => "Send the whole request body without pausing; the server stops waiting for a body that arrives too slowly.",
        StatusCodes.Status429TooManyRequests => "Retry after the seconds in Retry-After: the server builds only a few reports at a time (Api:ReportConcurrency, Api:ReportQueue).",
        StatusCodes.Status413PayloadTooLarge => "Send fewer or smaller files per request: the request body is over the operation's limit, at most Api:MaxRequestBytes.",
        >= 500 => "Retry later; if it persists, report the traceId of this response.",
        _ => "Use the method and content type the operation declares in /openapi/v1.json.",
    };

    public static ProblemHttpResult Of(string code, string detail, string fix, params object[] errors) =>
        Of(StatusCodes.Status400BadRequest, code, detail, fix, errors);

    /// <summary>The title is set as the problem is written (<see cref="AddCodedProblemDetails"/>).</summary>
    public static ProblemHttpResult Of(int status, string code, string detail, string fix, params object[] errors) =>
        TypedResults.Problem(detail, type: Type(code), statusCode: status,
            extensions: new Dictionary<string, object?> { ["errors"] = errors, ["fix"] = fix });

    /// <summary>The serializer has no exception of its own for a property the type does not have, only this message (RequestBodyTests
    /// and RequestFieldsApiTests fail if a runtime words it otherwise).</summary>
    public static bool IsUnknownField(JsonException e) => e.Message.Contains("could not be mapped to any .NET member", StringComparison.Ordinal);

    /// <summary>Without <paramref name="echoPath"/> only the matched route's template comes back, no part of a caller's URL.</summary>
    public static IServiceCollection AddCodedProblemDetails(this IServiceCollection services, ProblemCodeTexts texts, bool echoPath = true) =>
        services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
        {
            var problem = ctx.ProblemDetails;
            var writtenByFramework = problem.Type is null || problem.Type.StartsWith("https://", StringComparison.Ordinal);
            if (writtenByFramework) CompleteFrameworkProblem(ctx, texts, echoPath);
            else if (problem.Type!.StartsWith(TypePrefix, StringComparison.Ordinal)) problem.Title = Title(texts, problem.Type[TypePrefix.Length..], ctx.HttpContext);
        });

    private static void CompleteFrameworkProblem(ProblemDetailsContext ctx, ProblemCodeTexts texts, bool echoPath)
    {
        var problem = ctx.ProblemDetails;
        var status = problem.Status ?? ctx.HttpContext.Response.StatusCode;
        var code = CodeOf(status);
        (problem.Type, problem.Title) = (Type(code), Title(texts, code, ctx.HttpContext));
        problem.Detail ??= texts(code)?.Description;
        var method = ctx.HttpContext.Request.Method;
        problem.Extensions.TryAdd("errors", echoPath
            ? new object[] { new { method, path = ctx.HttpContext.Request.Path.Value } }
            : [new { method, route = (ctx.HttpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText }]);
        problem.Extensions.TryAdd("fix", Fix(status));
        if (!echoPath) problem.Instance = null;
    }

    // A code without a text is a defect each host's text test finds; the response is still written, titled by the code.
    private static string Title(ProblemCodeTexts texts, string code, HttpContext http)
    {
        if (texts(code) is { } text) return text.Name;
        if (http.RequestServices.GetService<ILoggerFactory>() is { } loggers) CodeWithoutText(loggers.CreateLogger(typeof(ProblemResponses)), code);
        return code;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The problem code {Code} has no text on this host")]
    private static partial void CodeWithoutText(ILogger logger, string code);
}
