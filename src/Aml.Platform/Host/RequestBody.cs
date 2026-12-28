using System.Text.Json;
using System.Text.Json.Serialization;
using Aml.Contracts.Json;
using Aml.Core.SharedKernel;
using Aml.Hosting.Host;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Platform.Host;

public static class RequestBody
{
    private static readonly JsonSerializerOptions Exact =
        new(AmlJson.Options) { PropertyNameCaseInsensitive = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false };

    public static async Task<(T? Request, ProblemHttpResult? Refused)> ReadAsync<T>(HttpRequest http, string fix, CancellationToken ct) where T : class
    {
        if (!http.HasJsonContentType())
            return (null, new CodedProblem(StatusCodes.Status415UnsupportedMediaType, ProblemCodes.HttpError, "The body is not JSON.",
                "Send the body as application/json.").With(new { parameter = "body", problem = "TYPE" }));
        try
        {
            return (await JsonSerializer.DeserializeAsync<T>(http.Body, Exact, ct), null);
        }
        catch (JsonException e) when (ProblemResponses.IsUnknownField(e))
        {
            return (null, ProblemResponses.Invalid("The body has a field this operation does not take; a field's name is matched by case.", fix,
                new { parameter = "body", problem = "UNKNOWN_FIELD" }));
        }
        catch (Exception e) when (e is JsonException or ArgumentOutOfRangeException)
        {
            return (null, ProblemResponses.Invalid("The body is not readable JSON.", fix, new { parameter = "body", problem = "MALFORMED" }));
        }
        catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return (null, TooLarge(http, fix));
        }
    }

    public static string? CountProblem(int? count, int max)
    {
        if (count is null or 0) return "MISSING";
        return count > max ? "COUNT" : null;
    }

    private static ProblemHttpResult TooLarge(HttpRequest http, string fix)
    {
        var limit = http.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize;
        return new CodedProblem(StatusCodes.Status413PayloadTooLarge, ProblemCodes.HttpError, $"The body is over {limit} bytes.", fix)
            .With(new { parameter = "body", problem = "SIZE" });
    }
}
