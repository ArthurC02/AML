using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Aml.Hosting.Host;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;

namespace Aml.Api.Host;

internal static class RequestFields
{
    public static Action<JsonTypeInfo> RefuseUnknown(params Type[] requests) => type =>
    {
        if (requests.Contains(type.Type)) type.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    };

    public static ProblemHttpResult? Unknown<TForm>(IFormCollection form)
    {
        var fields = Of(typeof(TForm));
        return form.Keys.Concat(form.Files.Select(f => f.Name)).All(name => fields.Contains(name, StringComparer.OrdinalIgnoreCase)) ? null : Refused(fields, item: null);
    }

    public static ProblemHttpResult? Unknown(JsonException e, Type body) =>
        ProblemResponses.IsUnknownField(e) ? Refused(Of(body.GetElementType() ?? body), Item(e.Path)) : null;

    private static string[] Of(Type request) => [.. request.GetProperties().Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name))];

    private static int? Item(string? path) =>
        path is ['$', '[', .. var rest] && int.TryParse(rest.AsSpan(0, Math.Max(rest.IndexOf(']', StringComparison.Ordinal), 0)), out var item) ? item : null;

    private static ProblemHttpResult Refused(string[] fields, int? item)
    {
        var error = new { parameter = "body", problem = "UNKNOWN_FIELD" };
        return Problems.Of(Problems.InvalidRequest, "The request has a field the operation does not take.",
            $"Send only the fields the operation takes: {string.Join(", ", fields)}.", item is { } i ? new { item = i, error } : error);
    }
}

internal sealed class UnknownFieldProblemHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var body = httpContext.Features.Get<IExceptionHandlerFeature>()?.Endpoint?.Metadata.GetMetadata<IAcceptsMetadata>()?.RequestType;
        if (exception is not BadHttpRequestException { InnerException: JsonException e } || body is null || RequestFields.Unknown(e, body) is not { } problem) return false;
        await problem.ExecuteAsync(httpContext);
        return true;
    }
}
