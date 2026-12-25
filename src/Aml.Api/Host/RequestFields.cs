using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Aml.Hosting.Host;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;

namespace Aml.Api.Host;

/// <summary>A request holds only the fields its operation has: a misspelt pageIds or pageUrls, passed over, would analyse a
/// Case without the page (pipeline-api-and-batch.md#errors). The name sent is the caller's text and never comes back.</summary>
internal static class RequestFields
{
    /// <summary>For the options requests are read with, naming the request types alone: an answer may gain a field.</summary>
    public static Action<JsonTypeInfo> RefuseUnknown(params Type[] requests) => type =>
    {
        if (requests.Contains(type.Type)) type.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    };

    /// <summary>Null when every form field and file part has a property of <typeparamref name="TForm"/>.</summary>
    public static ProblemHttpResult? Unknown<TForm>(IFormCollection form)
    {
        var fields = Of(typeof(TForm));
        return form.Keys.Concat(form.Files.Select(f => f.Name)).All(name => fields.Contains(name, StringComparer.OrdinalIgnoreCase)) ? null : Refused(fields, item: null);
    }

    /// <summary>Null when the body failed for another reason than an unknown property.</summary>
    public static ProblemHttpResult? Unknown(JsonException e, Type body) =>
        ProblemResponses.IsUnknownField(e) ? Refused(Of(body.GetElementType() ?? body), Item(e.Path)) : null;

    private static string[] Of(Type request) => [.. request.GetProperties().Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name))];

    // The index of a batch item in a path as $[3].pageId; the rest of the path holds the caller's name.
    private static int? Item(string? path) =>
        path is ['$', '[', .. var rest] && int.TryParse(rest.AsSpan(0, Math.Max(rest.IndexOf(']', StringComparison.Ordinal), 0)), out var item) ? item : null;

    private static ProblemHttpResult Refused(string[] fields, int? item)
    {
        var error = new { parameter = "body", problem = "UNKNOWN_FIELD" };
        return Problems.Of(Problems.InvalidRequest, "The request has a field the operation does not take.",
            $"Send only the fields the operation takes: {string.Join(", ", fields)}.", item is { } i ? new { item = i, error } : error);
    }
}

/// <summary>A JSON body the framework binds, refused for an unknown property; another body it cannot read keeps its own problem.</summary>
internal sealed class UnknownFieldProblemHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // The exception middleware has taken the endpoint off the request by now.
        var body = httpContext.Features.Get<IExceptionHandlerFeature>()?.Endpoint?.Metadata.GetMetadata<IAcceptsMetadata>()?.RequestType;
        if (exception is not BadHttpRequestException { InnerException: JsonException e } || body is null || RequestFields.Unknown(e, body) is not { } problem) return false;
        await problem.ExecuteAsync(httpContext);
        return true;
    }
}
