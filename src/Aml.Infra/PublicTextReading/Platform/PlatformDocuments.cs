using System.Net;
using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Platform;

namespace Aml.Infra.PublicTextReading.Platform;

/// <summary>The bank's client of the platform's documents operations (platform-contract.md#operations). Nothing of the bank's
/// leaves but URLs and page ids. Every answer is checked before use: a missing or unknown value refuses the whole answer,
/// nothing is defaulted.</summary>
public sealed class PlatformDocuments(HttpClient http, TimeSpan timeout, TimeProvider clock, Func<string, string, bool> knownCode,
    Action<string, int?, TimeSpan>? observe = null) : IReceivedPages
{
    public const string ReadUrls = "readUrls";
    public const string GetDocument = "getDocument";
    public const string GetDocuments = "getDocuments";
    public const string ReleaseDocument = "releaseDocument";

    private const string Path = "v1/documents";
    private const string LookupPath = "v1/documents/lookup";

    /// <summary>All chunks within one timeout.</summary>
    public Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct) =>
        WithinTimeoutAsync<IReadOnlyList<PageReceipt>>(async within =>
        {
            var receipts = new List<PageReceipt>(canonicalUrls.Count);
            foreach (var urls in canonicalUrls.Chunk(ReadUrlsRequest.MaxUrls))
                receipts.AddRange(await ReadUrlsAsync(urls, transient, within).ConfigureAwait(false));
            return receipts;
        }, ct);

    private async Task<IReadOnlyList<PageReceipt>> ReadUrlsAsync(string[] urls, bool transient, CancellationToken within)
    {
        using var message = PlatformCall.Request(HttpMethod.Post, Path, JsonSerializer.Serialize(new ReadUrlsRequest(urls, transient ? true : null), PlatformJson.Outbound));
        var (status, answer) = await PlatformCall.SendAsync(http, message, timeout, clock, Observer(ReadUrls), within).ConfigureAwait(false);
        using var document = answer!;
        if (status != HttpStatusCode.OK) throw new InvalidDataException($"The platform answered readUrls with {(int)status}; the contract answers 200.");
        return DocumentAnswers.Receipts(document, [.. urls.Select(PageId.Of)]);
    }

    // A call of many chunks ends PLATFORM_UNAVAILABLE at one bound, not one a chunk.
    private async Task<T> WithinTimeoutAsync<T>(Func<CancellationToken, Task<T>> calls, CancellationToken ct)
    {
        using var deadline = new CancellationTokenSource(timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            return await calls(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new PlatformUnavailableException("The platform did not answer every request of the call within the timeout.", e);
        }
    }

    public async Task<PageRecord?> GetAsync(PageId pageId, CancellationToken ct)
    {
        using var message = PlatformCall.Request(HttpMethod.Get, $"{Path}/{pageId}");
        var (status, answer) = await PlatformCall.SendAsync(http, message, timeout, clock, Observer(GetDocument), ct, bodilessAnswer: HttpStatusCode.NotFound).ConfigureAwait(false);
        if (answer is null) return null;
        using var document = answer;
        if (status != HttpStatusCode.OK) throw new InvalidDataException($"The platform answered getDocument with {(int)status}; the contract answers 200 or 404.");
        return DocumentAnswers.Document(document, pageId, knownCode);
    }

    /// <summary>Counted from when a line's read starts, not while the caller holds a page. The platform writes a heartbeat every
    /// <see cref="GetDocumentsRequest.HeartbeatInterval"/>, so a silent answer is a stalled one.</summary>
    public static readonly TimeSpan IdleBound = TimeSpan.FromSeconds(30);

    /// <summary>Two bounds: <see cref="IdleBound"/> a line, and the wait plus Platform:TimeoutSeconds for the whole read. Unreachable,
    /// cut off, a bound passed, 5xx, 408, 429, another media type or an unparseable line is <see cref="PlatformUnavailableException"/>;
    /// another 4xx <see cref="PlatformRequestRejectedException"/>; a line breaking the contract <see cref="InvalidDataException"/>; the
    /// caller's own cancellation passes as itself.</summary>
    public async IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<PageId> pageIds, TimeSpan wait,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        if (wait < TimeSpan.Zero || wait > TimeSpan.FromSeconds(GetDocumentsRequest.MaxWaitSeconds)) throw new ArgumentOutOfRangeException(nameof(wait));
        // A part of a second is the caller's error, never dropped.
        if (wait.Ticks % TimeSpan.TicksPerSecond != 0) throw new ArgumentException("A wait on the platform is whole seconds.", nameof(wait));
        var ids = pageIds.Distinct().ToList();
        IReceivedPages.CheckWaited(ids.Count, wait);
        var waitSeconds = (int)wait.TotalSeconds;
        using var overall = new CancellationTokenSource(wait + timeout, clock);
        using var idle = new CancellationTokenSource(Timeout.InfiniteTimeSpan, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, overall.Token, idle.Token);
        var pages = ids.Chunk(GetDocumentsRequest.MaxPageIds).ToAsyncEnumerable().SelectMany(chunk => RequestAsync(chunk, waitSeconds, idle, linked.Token, ct));
        await foreach (var page in pages.ConfigureAwait(false))
            yield return page;
    }

    private async IAsyncEnumerable<SettledPage> RequestAsync(PageId[] chunk, int waitSeconds, CancellationTokenSource idle, CancellationToken bounded,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        string[] texts = [.. chunk.Select(id => id.ToString())];
        using var message = PlatformCall.Request(HttpMethod.Post, LookupPath,
            JsonSerializer.Serialize(new GetDocumentsRequest(texts, waitSeconds == 0 ? null : waitSeconds), PlatformJson.Outbound));
        var asked = texts.ToHashSet(StringComparer.Ordinal);
        using var observation = new PlatformCall.Observation(clock, Observer(GetDocuments));
        // The platform starts its answer at once: the status and headers are due within the idle bound too.
        idle.CancelAfter(IdleBound);
        using var response = await PlatformCall.SendStreamedAsync(http, message, GetDocumentsRequest.MediaType, observation, bounded, ct).ConfigureAwait(false);
        await foreach (var page in DocumentStream.PagesAsync(response, asked, idle, knownCode, bounded, ct).ConfigureAwait(false))
            yield return page;
    }

    /// <summary>Every page is tried, so one that fails leaves none of the others unreleased; the first failure is thrown after.</summary>
    public async Task ReleaseAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct)
    {
        Exception? first = null;
        foreach (var pageId in pageIds)
        {
            var failure = await ReleaseFailureAsync(pageId, ct).ConfigureAwait(false);
            first ??= failure;
        }
        if (first is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(first);
    }

    private async Task<Exception?> ReleaseFailureAsync(PageId pageId, CancellationToken ct)
    {
        try
        {
            await ReleaseAsync(pageId, ct).ConfigureAwait(false);
            return null;
        }
#pragma warning disable CA1031 // kept and thrown after the other pages are tried
        catch (Exception e) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            return e;
        }
    }

    private async Task ReleaseAsync(PageId pageId, CancellationToken ct)
    {
        using var message = PlatformCall.Request(HttpMethod.Delete, $"{Path}/{pageId}");
        var (status, answer) = await PlatformCall.SendAsync(http, message, timeout, clock, Observer(ReleaseDocument), ct, bodilessAnswer: HttpStatusCode.NoContent).ConfigureAwait(false);
        answer?.Dispose();
        if (status != HttpStatusCode.NoContent) throw new InvalidDataException($"The platform answered releaseDocument with {(int)status}; the contract answers 204.");
    }

    private Action<int?, TimeSpan>? Observer(string operation) => observe is null ? null : (status, elapsed) => observe(operation, status, elapsed);
}
