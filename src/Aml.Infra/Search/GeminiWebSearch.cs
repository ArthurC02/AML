using System.Diagnostics;
using System.Net;
using Aml.Core.Search;
using Aml.Infra.PublicTextReading.Web;

namespace Aml.Infra.Search;

/// <summary>The grounding search's provider (external-sources.md#the-gemini-provider).</summary>
public sealed class GeminiWebSearch(HttpClient http, GeminiSettings settings, Func<string, CancellationToken, Task<IPAddress[]>> resolve, TimeProvider clock) : IWebSearch
{
    public const string HttpClientName = "aml-gemini";

    private readonly GenerateContentCall call = new(http, settings);

    private readonly RedirectLinks links = new(http, resolve);

    private readonly TimeSpan timeout = settings.Timeout;

    public string Provider => "gemini";

    /// <summary>The URL guard's, and no trace context or baggage leaves with a request.</summary>
    public static HttpMessageHandler Handler(Func<string, CancellationToken, Task<IPAddress[]>> resolve)
    {
        var handler = UrlGuard.Handler(resolve);
        handler.ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator();
        return handler;
    }

    public async Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct)
    {
        IWebSearch.Require(query, count);
        using var deadline = new CancellationTokenSource(timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            using var answer = await call.GenerateAsync(query, linked.Token).ConfigureAwait(false);
            var (sources, suggestions) = GroundingSources.Read(answer.RootElement, count);
            return new WebSearchAnswer(await links.ResultsAsync(sources, linked.Token).ConfigureAwait(false), suggestions);
        }
        // No inner exception is kept: a handler's message may name a header or quote what it read.
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new WebSearchUnavailableException("Gemini did not answer within the timeout.");
        }
        catch (HttpRequestException e) when (!ct.IsCancellationRequested)
        {
            throw new WebSearchUnavailableException($"Gemini could not be reached ({e.HttpRequestError}).");
        }
    }
}
