using System.Text.Json;
using System.Text.Json.Serialization;
using Aml.Contracts.Json;
using Aml.Hosting.Host;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Platform.Host;

/// <summary>Reads every operation's body. Not bound by the framework, which logs a parser's message quoting the character it
/// stopped at: a refusal here quotes nothing of the body, a field's name included.</summary>
public static class RequestBody
{
    // For requests alone: AmlJson.Options also reads stored records, whose older fields must stay readable.
    private static readonly JsonSerializerOptions Exact =
        new(AmlJson.Options) { PropertyNameCaseInsensitive = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false };

    /// <param name="fix">Names every field the operation takes.</param>
    public static async Task<(T? Request, ProblemHttpResult? Refused)> ReadAsync<T>(HttpRequest http, string fix, CancellationToken ct) where T : class
    {
        if (!http.HasJsonContentType())
            return (null, ProblemResponses.Of(StatusCodes.Status415UnsupportedMediaType, ProblemResponses.HttpError, "The body is not JSON.",
                "Send the body as application/json.", new { parameter = "body", problem = "TYPE" }));
        try
        {
            return (await JsonSerializer.DeserializeAsync<T>(http.Body, Exact, ct), null);
        }
        catch (JsonException e) when (ProblemResponses.IsUnknownField(e))
        {
            return (null, ProblemResponses.Of(ProblemResponses.InvalidRequest, "The body has a field this operation does not take; a field's name is matched by case.", fix,
                new { parameter = "body", problem = "UNKNOWN_FIELD" }));
        }
        catch (Exception e) when (e is JsonException or ArgumentOutOfRangeException) // a date its type cannot hold (month 13)
        {
            return (null, ProblemResponses.Of(ProblemResponses.InvalidRequest, "The body is not readable JSON.", fix, new { parameter = "body", problem = "MALFORMED" }));
        }
        catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            var limit = http.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize;
            return (null, ProblemResponses.Of(StatusCodes.Status413PayloadTooLarge, ProblemResponses.HttpError, $"The body is over {limit} bytes.", fix,
                new { parameter = "body", problem = "SIZE" }));
        }
    }
}
