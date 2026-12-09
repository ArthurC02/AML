using System.Net;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Core.Screening;

namespace Aml.Infra.Platform;

/// <summary>The body of <c>POST /v1/documents</c> (<c>readUrls</c>): the URLs of one request, and <c>transient: true</c> for
/// pages the grounding search kept (absent: kept pages), nothing else. The platform refuses a request with none or more than
/// <see cref="MaxUrls"/>; the bank's client never sends one.</summary>
public sealed record ReadUrlsRequest(IReadOnlyList<string?>? Urls, bool? Transient = null)
{
    /// <summary>The most URLs one request carries: a public figure's news by the hundred in one request or two.</summary>
    public const int MaxUrls = 500;
}

/// <summary>The answer of <c>readUrls</c>: one entry per URL of the request, in its order, each the page's receipt (never its
/// text or reading) or the rule of <see cref="PageUrl.Read"/> the URL breaks, never the URL. Its schemaVersion is
/// <see cref="DocumentResponse.CurrentSchemaVersion"/>. At most 500 receipts of a few hundred bytes each: the answer stays small.</summary>
public sealed record ReadUrlsResponse(int SchemaVersion, IReadOnlyList<ReceivedUrl> Pages);

/// <summary>The body of <c>POST /v1/documents/lookup</c> (<c>getDocuments</c>): the page ids of one request, at most
/// <see cref="MaxPageIds"/>, and how long the answer may wait for pages still PENDING, <c>waitSeconds</c> (absent: 0, at most
/// <see cref="MaxWaitSeconds"/>); nothing else.</summary>
public sealed record GetDocumentsRequest(IReadOnlyList<string?>? PageIds, int? WaitSeconds = null)
{
    /// <summary>The most page ids one request carries, as many as <c>readUrls</c> takes URLs: the answer is a stream of one
    /// page a line, so this bounds no memory.</summary>
    public const int MaxPageIds = 500;

    /// <summary>The longest wait one request may ask for.</summary>
    public const int MaxWaitSeconds = 300;

    /// <summary>The media type of the answer: one JSON object a line.</summary>
    public const string MediaType = "application/x-ndjson";
}

/// <summary>A page line of the <c>getDocuments</c> answer: the page id, and the page as <see cref="DocumentResponse"/> holds it,
/// or null (always written, as null) for an id no page has.</summary>
public sealed record DocumentLine(int SchemaVersion, string PageId,
    [property: System.Text.Json.Serialization.JsonRequired]
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.Never)] PageRecord? Document);

/// <summary>A heartbeat line of the <c>getDocuments</c> answer, written while no page has come for
/// <see cref="DocumentLines.HeartbeatInterval"/>: the ids asked for and not yet answered. It answers nothing; it keeps the
/// connection from looking idle.</summary>
public sealed record DocumentsWaiting(int SchemaVersion, IReadOnlyList<string> Waiting);

/// <summary>The last line of the <c>getDocuments</c> answer: <c>complete</c> true, and the ids asked for that are still
/// PENDING (never yielded). A stream without it is incomplete.</summary>
public sealed record DocumentsEnd(int SchemaVersion, bool Complete, IReadOnlyList<string> Pending);

/// <summary>The <c>getDocuments</c> answer on the wire, written by the platform's endpoint: a <see cref="DocumentLine"/> per page
/// as the pages settle, each flushed as written, a <see cref="DocumentsWaiting"/> whenever no line was written for
/// <see cref="HeartbeatInterval"/>, then the <see cref="DocumentsEnd"/>. The heartbeat is the wire's, written here, so the
/// enumeration (<c>PageService.GetAllAsync</c>) stays the pages' rule alone and knows nothing of a connection.</summary>
public static class DocumentLines
{
    /// <summary>The longest the answer stays silent: a heartbeat line is written after this long without a line.</summary>
    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(10);

    private static readonly byte[] NewLine = "\n"u8.ToArray();

    /// <summary>Writes each page yielded as its line, flushed, a heartbeat after every <see cref="HeartbeatInterval"/> without a
    /// line (on <paramref name="clock"/>), then the last line naming the distinct ids of <paramref name="pageIds"/> never
    /// yielded. A failure of the enumeration or of the writing ends the stream without its last line; the caller's
    /// cancellation (a client gone) stops the enumeration and the writing only.</summary>
    public static async Task WriteAsync(Stream body, IReadOnlyList<string> pageIds, IAsyncEnumerable<SettledPage> pages, TimeProvider clock, CancellationToken ct)
    {
        var answer = new Answer(body, pageIds.Distinct(StringComparer.Ordinal).ToList(), clock, ct);
        // The enumeration is cancelled on any way out, a failed write too, so it never holds the request to its wait.
        using var reading = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var settled = pages.GetAsyncEnumerator(reading.Token);
        var next = settled.MoveNextAsync().AsTask();
        try
        {
            while (await answer.NextAsync(next).ConfigureAwait(false))
            {
                await answer.PageAsync(settled.Current).ConfigureAwait(false);
                next = settled.MoveNextAsync().AsTask();
            }
        }
        finally
        {
            // The enumeration may still be running (the writing failed or was cancelled): it is cancelled and let finish before
            // it is disposed. Its outcome is not this method's: the writing's already is.
            await reading.CancelAsync().ConfigureAwait(false);
            await next.ContinueWith(static _ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default).ConfigureAwait(false);
            await settled.DisposeAsync().ConfigureAwait(false);
        }
        await answer.EndAsync().ConfigureAwait(false);
    }

    /// <summary>The answer as it is written: the distinct ids asked for, those a page line has answered, and the lines.</summary>
    private sealed class Answer(Stream body, List<string> asked, TimeProvider clock, CancellationToken ct)
    {
        private readonly HashSet<string> _yielded = new(StringComparer.Ordinal);

        /// <summary>Whether the enumeration gave a next page, waited for with a heartbeat line written after every
        /// <see cref="HeartbeatInterval"/> without it.</summary>
        public async Task<bool> NextAsync(Task<bool> next)
        {
            while (!await CameOrBeatAsync(next).ConfigureAwait(false)) { }
            return await next.ConfigureAwait(false);
        }

        // One heartbeat interval of the wait: true when the enumeration's step came within it; false when it passed first, the
        // heartbeat line then written.
        private async Task<bool> CameOrBeatAsync(Task<bool> next)
        {
            using var beat = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var heartbeat = Task.Delay(HeartbeatInterval, clock, beat.Token);
            if (await Task.WhenAny(next, heartbeat).ConfigureAwait(false) == heartbeat)
            {
                await heartbeat.ConfigureAwait(false); // a cancellation (the client gone) ends the writing here
                await LineAsync(body, new DocumentsWaiting(DocumentResponse.CurrentSchemaVersion, Unanswered()), ct).ConfigureAwait(false);
                return false;
            }
            await beat.CancelAsync().ConfigureAwait(false);
            return true;
        }

        public async Task PageAsync(SettledPage page)
        {
            _yielded.Add(page.PageId);
            // The page as stored; its job ran on the platform and its ids mean nothing to the bank's job table.
            await LineAsync(body, new DocumentLine(DocumentResponse.CurrentSchemaVersion, page.PageId,
                page.Page is { } stored ? stored with { JobId = null, BatchId = null } : null), ct).ConfigureAwait(false);
        }

        public Task EndAsync() => LineAsync(body, new DocumentsEnd(DocumentResponse.CurrentSchemaVersion, true, Unanswered()), ct);

        private List<string> Unanswered() => [.. asked.Where(id => !_yielded.Contains(id))];
    }

    private static async Task LineAsync<T>(Stream body, T line, CancellationToken ct)
    {
        await JsonSerializer.SerializeAsync(body, line, CaseJson.Options, ct).ConfigureAwait(false);
        await body.WriteAsync(NewLine, ct).ConfigureAwait(false);
        await body.FlushAsync(ct).ConfigureAwait(false);
    }
}

/// <summary>The answer of <c>getDocument</c>: the page as the platform stores it, without the platform's job id and batch
/// id, which mean nothing to the bank's job table.</summary>
public sealed record DocumentResponse(int SchemaVersion, PageRecord Document)
{
    /// <summary>The shape this build writes and reads, of this answer, each line of the <c>getDocuments</c> stream
    /// (<see cref="DocumentLine"/>, <see cref="DocumentsEnd"/>) and <see cref="ReadUrlsResponse"/>; any other is refused, not
    /// half-read. 2: the page gained its judgment.</summary>
    public const int CurrentSchemaVersion = 2;
}

/// <summary>
/// The bank side's client of the platform's <c>readUrls</c>, <c>getDocument</c>, <c>getDocuments</c> and <c>releaseDocument</c>
/// (platform-contract.md), the received pages in the platform mode: the URLs (and whether the pages are transient) travel in the
/// body of <c>POST /v1/documents</c>, page ids in the body of <c>POST /v1/documents/lookup</c> or the path of <c>GET</c> and
/// <c>DELETE /v1/documents/{pageId}</c>, and nothing else of the bank's leaves; many URLs are one request each
/// <see cref="ReadUrlsRequest.MaxUrls"/>, answered with receipts, within one timeout; many pages one request each
/// <see cref="GetDocumentsRequest.MaxPageIds"/>, answered as a stream of one page a line, read as it arrives. The request,
/// the timeout and the error mapping are <see cref="PlatformNewsStageReadings"/>'s (<see cref="PlatformCall"/>, same
/// HttpClient and handler). Every answer is checked before use: a missing or unknown value refuses the whole answer, nothing
/// is defaulted. The page comes back with no job id and no batch id: its job ran on the platform.
/// </summary>
/// <param name="observe">Told the operation (<c>readUrls</c>, <c>getDocument</c>, <c>getDocuments</c>, <c>releaseDocument</c>), the HTTP status (null with none) and the elapsed time of every call.</param>
public sealed class PlatformDocuments(HttpClient http, TimeSpan timeout, TimeProvider clock, Action<string, int?, TimeSpan>? observe = null) : IReceivedPages
{
    public const string ReadUrls = "readUrls";
    public const string GetDocument = "getDocument";
    public const string GetDocuments = "getDocuments";
    public const string ReleaseDocument = "releaseDocument";

    private const string Path = "v1/documents";
    private const string LookupPath = "v1/documents/lookup";

    private static readonly HashSet<string> StatusNames = [.. Enum.GetNames<PageStatus>().Select(JsonNamingPolicy.SnakeCaseUpper.ConvertName)];

    /// <summary>One <c>readUrls</c> request each <see cref="ReadUrlsRequest.MaxUrls"/> URLs (none for an empty list), all
    /// within one timeout; one receipt per URL, in order.</summary>
    /// <exception cref="PlatformUnavailableException">As for readText: unreachable, past the timeout, 5xx, 408, 429, a success that is not JSON.</exception>
    /// <exception cref="PlatformRequestRejectedException">Any other status that is not success.</exception>
    /// <exception cref="InvalidDataException">An answer that is not the contract's (<see cref="Receipts"/>): a status other than
    /// 200, another number of entries, an entry without its receipt (a rule, for a URL the bank sent canonical).</exception>
    public Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct) =>
        WithinTimeoutAsync<IReadOnlyList<PageReceipt>>(async within =>
        {
            var receipts = new List<PageReceipt>(canonicalUrls.Count);
            foreach (var urls in canonicalUrls.Chunk(ReadUrlsRequest.MaxUrls))
            {
                using var message = PlatformCall.Request(HttpMethod.Post, Path, JsonSerializer.Serialize(new ReadUrlsRequest(urls, transient ? true : null), PlatformCall.Outbound));
                var (status, answer) = await PlatformCall.SendAsync(http, message, timeout, clock, Observer(ReadUrls), within).ConfigureAwait(false);
                using var document = answer!;
                if (status != HttpStatusCode.OK) throw new InvalidDataException($"The platform answered readUrls with {(int)status}; the contract answers 200.");
                receipts.AddRange(Receipts(document, [.. urls.Select(PageUrl.PageId)]));
            }
            return receipts;
        }, ct);

    // Every request of one call within one timeout from its start: a call of many chunks ends PLATFORM_UNAVAILABLE at one bound,
    // not at one bound a chunk. The caller's own cancellation passes as it is.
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

    /// <summary>The page, or null when the platform has none (404). An id that is not 64 lower-case hex digits names no page:
    /// null, and nothing is sent.</summary>
    /// <exception cref="PlatformUnavailableException">As for <see cref="SubmitAsync"/>.</exception>
    /// <exception cref="PlatformRequestRejectedException">As for <see cref="SubmitAsync"/>.</exception>
    /// <exception cref="InvalidDataException">An answer that is not the contract's (<see cref="Document"/>).</exception>
    public async Task<PageRecord?> GetAsync(string pageId, CancellationToken ct)
    {
        if (!PageUrl.IsPageId(pageId)) return null;
        using var message = PlatformCall.Request(HttpMethod.Get, $"{Path}/{pageId}");
        var (status, answer) = await PlatformCall.SendAsync(http, message, timeout, clock, Observer(GetDocument), ct, bodilessAnswer: HttpStatusCode.NotFound).ConfigureAwait(false);
        if (answer is null) return null;
        using var document = answer;
        if (status != HttpStatusCode.OK) throw new InvalidDataException($"The platform answered getDocument with {(int)status}; the contract answers 200 or 404.");
        return Document(document, pageId);
    }

    /// <summary>The longest a <c>getDocuments</c> read waits for its next line, counted from when it starts reading it (the
    /// time the caller spends on a page yielded is not counted). The platform writes a heartbeat line every
    /// <see cref="DocumentLines.HeartbeatInterval"/> while it waits, so a silent answer is a stalled one.</summary>
    public static readonly TimeSpan IdleBound = TimeSpan.FromSeconds(30);

    /// <summary>The pages as they settle (<see cref="IReceivedPages.GetAllAsync"/>): an id of another shape than a page id's is
    /// yielded null at once and not sent; the distinct others in one <c>getDocuments</c> request asking for the whole seconds of
    /// <paramref name="wait"/>, or with no wait in requests of up to <see cref="GetDocumentsRequest.MaxPageIds"/>, one after
    /// another; the answer read a line at a time as it arrives, each page yielded once checked, a heartbeat line checked and
    /// passed over. Two bounds: no line for longer than <see cref="IdleBound"/> from when the read of it starts, and the whole
    /// read no longer than the wait plus Platform:TimeoutSeconds.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A wait below zero or over <see cref="GetDocumentsRequest.MaxWaitSeconds"/>.</exception>
    /// <exception cref="ArgumentException">A wait that is not whole seconds, or a wait above zero for more than
    /// <see cref="IReceivedPages.MaxWaitedPageIds"/> distinct ids (the port's bound: one request carries the wait).</exception>
    /// <exception cref="PlatformUnavailableException">Every failure of the read: as for <see cref="SubmitAsync"/>, and an answer
    /// that is not <see cref="GetDocumentsRequest.MediaType"/>, a stream cut before its last line, a line that is not JSON, a
    /// transport failure while reading, either bound passing. The caller's own cancellation passes as itself.</exception>
    /// <exception cref="PlatformRequestRejectedException">As for <see cref="SubmitAsync"/>.</exception>
    /// <exception cref="InvalidDataException">A line that is not the contract's (<see cref="Line"/>), or a success other than 200.</exception>
    public async IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<string> pageIds, TimeSpan wait,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        if (wait < TimeSpan.Zero || wait > TimeSpan.FromSeconds(GetDocumentsRequest.MaxWaitSeconds)) throw new ArgumentOutOfRangeException(nameof(wait));
        // The wire takes whole seconds: a part of a second is the caller's error, never dropped.
        if (wait.Ticks % TimeSpan.TicksPerSecond != 0) throw new ArgumentException("A wait on the platform is whole seconds.", nameof(wait));
        var ids = pageIds.Distinct(StringComparer.Ordinal).ToList();
        IReceivedPages.CheckWaited(ids.Count, wait);
        var shaped = ids.Where(PageUrl.IsPageId).ToList();
        foreach (var id in ids.Where(id => !PageUrl.IsPageId(id))) yield return new(id, null);
        var waitSeconds = (int)wait.TotalSeconds;
        using var overall = new CancellationTokenSource(wait + timeout, clock);
        using var idle = new CancellationTokenSource(Timeout.InfiniteTimeSpan, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, overall.Token, idle.Token);
        foreach (var chunk in shaped.Chunk(GetDocumentsRequest.MaxPageIds))
            await foreach (var page in RequestAsync(chunk, waitSeconds, idle, linked.Token, ct).ConfigureAwait(false))
                yield return page;
    }

    // One getDocuments request of up to MaxPageIds ids, its pages as its answer's lines arrive, observed once it ends however
    // it ends. The status and headers, and each line, are due within the idle bound (`idle`, a source of `bounded`).
    private async IAsyncEnumerable<SettledPage> RequestAsync(string[] chunk, int waitSeconds, CancellationTokenSource idle, CancellationToken bounded,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        using var message = PlatformCall.Request(HttpMethod.Post, LookupPath,
            JsonSerializer.Serialize(new GetDocumentsRequest(chunk, waitSeconds == 0 ? null : waitSeconds), PlatformCall.Outbound));
        var asked = chunk.ToHashSet(StringComparer.Ordinal);
        var started = clock.GetTimestamp();
        int? status = null;
        // The platform starts its answer at once: the status and headers are due within the idle bound too.
        idle.CancelAfter(IdleBound);
        try
        {
            using var response = await PlatformCall.SendStreamedAsync(http, message, GetDocumentsRequest.MediaType, s => status = s, bounded, ct).ConfigureAwait(false);
            using var reader = new StreamReader(await ReadingAsync(() => response.Content.ReadAsStreamAsync(bounded), ct).ConfigureAwait(false), System.Text.Encoding.UTF8);
            await foreach (var page in PagesAsync(reader, asked, idle, bounded, ct).ConfigureAwait(false))
                yield return page;
        }
        finally
        {
            observe?.Invoke(GetDocuments, status, clock.GetElapsedTime(started));
        }
    }

    // The pages of one answer, read a line at a time up to its last line, a heartbeat passed over; the idle bound armed while a
    // line is being read, never while the caller holds a page.
    private static async IAsyncEnumerable<SettledPage> PagesAsync(StreamReader reader, HashSet<string> asked, CancellationTokenSource idle,
        CancellationToken bounded, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var yielded = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            idle.CancelAfter(IdleBound);
            var text = await ReadingAsync(() => reader.ReadLineAsync(bounded).AsTask(), ct).ConfigureAwait(false);
            idle.CancelAfter(Timeout.InfiniteTimeSpan);
            var (ended, page) = Line(text, asked, yielded);
            if (ended) yield break;
            if (page is not null) yield return page;
        }
    }

    // One step of reading a streamed answer: whatever fails it (a transport failure, a bound passing) is unavailability; the
    // caller's own cancellation passes as itself.
    private static async Task<T> ReadingAsync<T>(Func<Task<T>> read, CancellationToken ct)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is IOException or HttpRequestException or OperationCanceledException)
        {
            throw new PlatformUnavailableException("The platform's answer was cut off or did not go on within its bounds.", e);
        }
    }

    /// <summary>
    /// One line of a <c>getDocuments</c> answer (null: the stream ended): whether it is the last line, and the page it gives,
    /// checked as <see cref="Document"/> checks one (none for a heartbeat or the last line). A stream ended before its last line,
    /// or a line that is not JSON, is unavailability. A page line: schemaVersion 2, the page id of one asked for and not given
    /// before, and <c>document</c> present, the page of that id (not PENDING) or null. A heartbeat: <c>waiting</c>, ids asked
    /// for and not given. The last line: <c>complete</c> true and <c>pending</c> every id asked for and not given, and no other.
    /// </summary>
    private static (bool Ended, SettledPage? Page) Line(string? text, HashSet<string> asked, HashSet<string> yielded)
    {
        using var line = ParsedLine(text);
        var root = line.RootElement;
        PlatformCall.RequireSchemaVersion(root, DocumentResponse.CurrentSchemaVersion);
        if (root.TryGetProperty("complete", out _))
        {
            if (PlatformCall.Absent(root, typeof(DocumentsEnd)) is { } missing) throw new InvalidDataException($"The platform's document lacks a valid {missing}.");
            var end = PlatformCall.Read<DocumentsEnd>(line, GetDocuments) ?? throw Lacks("complete");
            if (!end.Complete || end.Pending.Count != end.Pending.Distinct(StringComparer.Ordinal).Count()
                || end.Pending.Any(id => !asked.Contains(id) || yielded.Contains(id)) || end.Pending.Count + yielded.Count != asked.Count)
                throw new InvalidDataException("The platform's last line does not name every page asked for and not answered.");
            return (true, null);
        }
        if (root.TryGetProperty("waiting", out _))
        {
            if (PlatformCall.Absent(root, typeof(DocumentsWaiting)) is { } missing) throw new InvalidDataException($"The platform's document lacks a valid {missing}.");
            var beat = PlatformCall.Read<DocumentsWaiting>(line, GetDocuments) ?? throw Lacks("waiting");
            if (beat.Waiting.Any(id => !asked.Contains(id) || yielded.Contains(id)))
                throw new InvalidDataException("The platform's heartbeat names a page not asked for or already answered.");
            return (false, null);
        }
        if (!root.TryGetProperty("pageId", out var id) || id.ValueKind != JsonValueKind.String) throw Lacks("pageId");
        var pageId = id.GetString()!;
        if (!asked.Contains(pageId)) throw new InvalidDataException("The platform answered with another page than the one asked for.");
        if (!yielded.Add(pageId)) throw new InvalidDataException("The platform answered a page twice.");
        if (!root.TryGetProperty("document", out var document)) throw Lacks("document");
        if (document.ValueKind != JsonValueKind.Null) Shape(document, pageId, Missing);
        if (PlatformCall.Absent(root, typeof(DocumentLine)) is { } absent) throw new InvalidDataException($"The platform's document lacks a valid {absent}.");
        var read = PlatformCall.Read<DocumentLine>(line, GetDocuments) ?? throw Lacks("document");
        if (read.Document is { Status: PageStatus.Pending }) throw new InvalidDataException("The platform answered a page still PENDING as settled.");
        return (false, new(pageId, read.Document is { } page ? Checked(page, pageId, "$.document") : null));
    }

    // A line of the answer as JSON (null: the stream ended); a stream ended before its last line, or a line that is not JSON,
    // is unavailability.
    private static JsonDocument ParsedLine(string? text)
    {
        if (text is null) throw new PlatformUnavailableException("The platform's answer ended before its last line.");
        try
        {
            return JsonDocument.Parse(text);
        }
        catch (JsonException e)
        {
            throw new PlatformUnavailableException("Something other than the platform answered: a line of the answer does not parse as JSON.", e);
        }
    }

    /// <summary>One <c>DELETE /v1/documents/{pageId}</c> (<c>releaseDocument</c>) a page, each answered 204 whether or not the
    /// platform removed anything; an id that is not a page id's shape is not sent. Every page is tried, so one that fails leaves
    /// none of the others unreleased; the first failure is thrown once all were tried (a cancellation of the caller at once).</summary>
    /// <exception cref="PlatformUnavailableException">As for <see cref="SubmitAsync"/>.</exception>
    /// <exception cref="PlatformRequestRejectedException">As for <see cref="SubmitAsync"/>.</exception>
    /// <exception cref="InvalidDataException">A success other than 204.</exception>
    public async Task ReleaseAsync(IReadOnlyList<string> pageIds, CancellationToken ct)
    {
        Exception? first = null;
        foreach (var pageId in pageIds.Where(PageUrl.IsPageId))
        {
            try
            {
                await ReleaseAsync(pageId, ct).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // kept and thrown after the other pages are tried
            catch (Exception e) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
            {
                first ??= e;
            }
        }
        if (first is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(first);
    }

    // One releaseDocument call: answered 204.
    private async Task ReleaseAsync(string pageId, CancellationToken ct)
    {
        using var message = PlatformCall.Request(HttpMethod.Delete, $"{Path}/{pageId}");
        var (status, answer) = await PlatformCall.SendAsync(http, message, timeout, clock, Observer(ReleaseDocument), ct, bodilessAnswer: HttpStatusCode.NoContent).ConfigureAwait(false);
        answer?.Dispose();
        if (status != HttpStatusCode.NoContent) throw new InvalidDataException($"The platform answered releaseDocument with {(int)status}; the contract answers 204.");
    }

    private Action<int?, TimeSpan>? Observer(string operation) => observe is null ? null : (status, elapsed) => observe(operation, status, elapsed);

    /// <summary>The receipts of a <c>readUrls</c> answer, one per URL asked in its order: schemaVersion 2, a <c>pages</c> list
    /// of as many entries as URLs asked, each entry the receipt of its page (never a rule: the bank sends canonical URLs only)
    /// with its page id, its URL, canonical and the page id's, a known status and its request time, a page fetched its fetch
    /// time, a REFUSED or FAILED page its problem; read strictly (<see cref="PlatformCall.Wire"/>: a text or reading in a
    /// receipt refuses the answer).</summary>
    private static IReadOnlyList<PageReceipt> Receipts(JsonDocument answer, string[] pageIds)
    {
        var root = answer.RootElement;
        PlatformCall.RequireSchemaVersion(root, DocumentResponse.CurrentSchemaVersion);
        if (!root.TryGetProperty("pages", out var list) || list.ValueKind != JsonValueKind.Array) throw Lacks("pages");
        if (list.GetArrayLength() != pageIds.Length) throw new InvalidDataException("The platform answered readUrls for another number of pages than asked.");
        foreach (var (entry, pageId) in list.EnumerateArray().Zip(pageIds))
        {
            if (entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("rule", out var rule) && rule.ValueKind != JsonValueKind.Null)
                throw new InvalidDataException("The platform answered a rule for a URL sent canonical.");
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("receipt", out var receipt) || receipt.ValueKind != JsonValueKind.Object) throw Lacks("receipt");
            Shape(receipt, pageId, MissingFromReceipt);
        }
        if (PlatformCall.Absent(root, typeof(ReadUrlsResponse)) is { } absent) throw new InvalidDataException($"The platform's document lacks a valid {absent}.");
        var read = PlatformCall.Read<ReadUrlsResponse>(answer, ReadUrls) ?? throw Lacks("pages");
        return [.. read.Pages.Select((entry, i) => entry.Receipt is { } receipt && receipt.PageId == pageIds[i]
            && PageUrl.Read(receipt.Url).Canonical == receipt.Url && PageUrl.PageId(receipt.Url) == pageIds[i] ? receipt : throw Lacks("url"))];
    }

    /// <summary>
    /// The page of a getDocument answer, checked before use. On the wire: schemaVersion 2; a document with the page id asked for, its URL,
    /// a known status and its request time; a READ page its text, content hash, fetch time and persons, each person its key,
    /// name, a known stage, read-by and lists; a REFUSED or FAILED page its problem and fetch time; and every value the
    /// contract makes mandatory, at any depth (<see cref="PlatformCall.Absent"/>: a value type left out would read as its
    /// default). Then read strictly (<see cref="PlatformCall.Wire"/>: the fields checked are the fields used), and the page
    /// itself: every enum one of its names and no null entry in any list (<see cref="PlatformCall.Invalid"/>), the URL
    /// canonical and the page id's, the content hash a SHA-256, the publication date and its source a pair the reading can
    /// give, the date a real one not after the fetch, and what the page's persons, events and models' readout say written
    /// in its text (<see cref="Unfaithful"/>), and a page judgment one the judgment can give (<see cref="JudgmentUnfaithful"/>). Each person's key is the bank's own, WEB:&lt;pageId&gt;-&lt;n&gt; in the
    /// page's order, whatever the wire holds: it is never taken from the platform.
    /// </summary>
    private static PageRecord Document(JsonDocument answer, string pageId)
    {
        PlatformCall.RequireSchemaVersion(answer.RootElement, DocumentResponse.CurrentSchemaVersion);
        if (!answer.RootElement.TryGetProperty("document", out var document) || document.ValueKind != JsonValueKind.Object) throw Lacks("document");
        Shape(document, pageId, Missing);
        if (PlatformCall.Absent(answer.RootElement, typeof(DocumentResponse)) is { } absent) throw new InvalidDataException($"The platform's document lacks a valid {absent}.");
        var page = PlatformCall.Read<DocumentResponse>(answer, "document")?.Document ?? throw Lacks("document");
        return Checked(page, pageId, "$.document");
    }

    // The wire's shape of one page (a document, or a receipt) before it is read: an object of the page id asked for with every
    // mandatory field.
    private static void Shape(JsonElement page, string pageId, Func<JsonElement, string?> missing)
    {
        if (page.ValueKind != JsonValueKind.Object) throw Lacks("document");
        if (!page.TryGetProperty("pageId", out var id) || id.ValueKind != JsonValueKind.String) throw Lacks("pageId");
        if (id.GetString() != pageId) throw new InvalidDataException("The platform answered with another page than the one asked for.");
        if (missing(page) is { } field) throw Lacks(field);
    }

    // The page read, checked itself (path: its JSON path in the answer).
    private static PageRecord Checked(PageRecord page, string pageId, string path)
    {
        if (page.PageId != pageId) throw new InvalidDataException("The platform answered with another page than the one asked for.");
        if ((PlatformCall.Invalid(page, path) ?? Unfaithful(page, path) ?? JudgmentUnfaithful(page, path)) is { } at) throw new InvalidDataException($"The platform's document holds no valid value at {at}.");
        if (PageUrl.Read(page.Url).Canonical != page.Url || PageUrl.PageId(page.Url) != pageId) throw Lacks("url");
        // A SHA-256 of the fetched body, as the fetcher writes it; the bank cannot recompute it, it never sees those bytes.
        if (page.ContentHash is { } hash && !(hash.Length == 64 && hash.All(char.IsAsciiHexDigitLower))) throw Lacks("contentHash");
        if (!PublishedAsRead(page)) throw Lacks("publishedOn");
        return page with { JobId = null, BatchId = null, Persons = page.Persons?.Select((p, i) => p with { ProfileKey = PageReadings.PersonKey(pageId, i + 1) }).ToList() };
    }

    // The publication date and its source as PageReadings.Published and the page job give them: a page read has its source,
    // with a date unless the source is MISSING; any other page has neither. A date without its source, or a source that
    // contradicts it, would be weighed as a publication the platform never read; a date that is not a real publication date
    // or is after the fetch (as PageReadings.Published bounds it) is one the reading never keeps, and readText refuses it.
    private static bool PublishedAsRead(PageRecord page) => page.Status == PageStatus.Read
        ? page.PublishedOnSource is { } source && (source == PublicationSource.Missing) == (page.PublishedOn is null)
            && (page.PublishedOn is not { } on || on.IsRealPublicationDate(DateOnly.FromDateTime(page.FetchedAt!.Value.UtcDateTime.AddHours(14))))
        : page.PublishedOn is null && page.PublishedOnSource is null;

    /// <summary>
    /// The path of the first value of a READ page that its reading cannot have given from its text (the text in its reading
    /// fold, as the reading and the digest check read it): a text longer than readText reads (<see cref="ReadTextItem.MaxTextLength"/>);
    /// a person's blank name or form, a form not written in the text, a name not written in it (unless it is the merged masked
    /// form of one of the forms, as a models' entity is named); a mention outside the text or not on one of the forms; an
    /// identifier's or event's offset outside the text (an identifier's not on its text); a stage reading the reading cannot
    /// give (<see cref="PlatformCall.StageUnfaithful"/>); an event's quote or actor not in the text; a models' readout not
    /// read from it. Null when there is none, and for a page not READ.
    /// </summary>
    private static string? Unfaithful(PageRecord page, string path)
    {
        static string N(int i) => i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (page.Status != PageStatus.Read) return null;
        if (page.Text!.Length > ReadTextItem.MaxTextLength) return $"{path}.text";
        var text = Aml.Core.Shared.TextFolding.ForReading(page.Text);
        bool Within(int at, int length) => at >= 0 && length >= 0 && at <= text.Length - length;
        foreach (var (p, i) in page.Persons!.Select((x, i) => (x, i)))
        {
            var at = $"{path}.persons[{N(i)}]";
            if (p.Forms.Select((f, k) => (f, k)).FirstOrDefault(x => string.IsNullOrWhiteSpace(x.f) || !PlatformCall.Written(x.f, text)) is { f: not null } form)
                return $"{at}.forms[{N(form.k)}]";
            if (string.IsNullOrWhiteSpace(p.Name) || !(PlatformCall.Written(p.Name, text) || p.Forms.Any(f => Aml.Core.Normalization.CjkText.MaskedForm(f) == p.Name)))
                return $"{at}.name";
            if (p.Mentions.Select((m, k) => (m, k)).FirstOrDefault(x => x.m.Length < 1 || !Within(x.m.At, x.m.Length) || !p.Forms.Contains(text.Substring(x.m.At, x.m.Length)))
                is { m: not null } mention)
                return $"{at}.mentions[{N(mention.k)}]";
            if (p.Identifiers.Select((d, k) => (d, k)).FirstOrDefault(x => x.d.At is { } a
                && !(x.d.Text is { Length: > 0 } t && Within(a, t.Length) && string.CompareOrdinal(text, a, t, 0, t.Length) == 0)) is { d: not null } identifier)
                return $"{at}.identifiers[{N(identifier.k)}].at";
            if (p.Events.Select((e, k) => (e, k)).FirstOrDefault(x => x.e.At is { } a && !Within(a, 1)) is { e: not null } located)
                return $"{at}.events[{N(located.k)}].at";
            if ((PlatformCall.StageUnfaithful(p.StageBasis, p.StageReasonCodes, p.StageReaders, [page.Text], $"{at}.stageBasis", $"{at}.stageReasonCodes", $"{at}.stageReaders")
                ?? PlatformCall.EventsUnfaithful(p.Events.Select(e => e.Event), text, $"{at}.events")) is { } wrong)
                return wrong;
        }
        if ((page.OtherEvents ?? []).Select((e, k) => (e, k)).FirstOrDefault(x => x.e.At is { } a && !Within(a, 1)) is { e: not null } other)
            return $"{path}.otherEvents[{N(other.k)}].at";
        return PlatformCall.EventsUnfaithful((page.OtherEvents ?? []).Select(e => e.Event), text, $"{path}.otherEvents")
            ?? PlatformCall.ModelUnfaithful(page.Model, text, $"{path}.model");
    }

    /// <summary>
    /// The path of the first value of a page judgment that <see cref="PageJudgments.JudgeAsync"/> cannot have given
    /// (external-sources.md#page-judgment): a judgment on a page not READ; a version blank or longer than
    /// <see cref="PageJudgments.MaxVersionLength"/> (a judgment always comes from a judge with one); JUDGED without a category, with a tier
    /// other than the category's (<see cref="PageJudgments.Tier"/>), organised outside SCAM_CLAIM, parties with category NONE
    /// or more than <see cref="PageJudgments.MaxParties"/>, a party's name blank or not written in the text (in its reading
    /// fold), or a party given twice (the same name, trimmed, ordinal, and kind); UNANSWERED with a category, a tier,
    /// organised or a party. Null when there is none.
    /// </summary>
    private static string? JudgmentUnfaithful(PageRecord page, string path)
    {
        var at = $"{path}.judgment";
        if (page.Judgment is not { } j) return null;
        if (page.Status != PageStatus.Read) return at;
        if (string.IsNullOrWhiteSpace(j.Version) || j.Version.Length > PageJudgments.MaxVersionLength) return $"{at}.version";
        if (j.Status == PageJudgmentStatus.Unanswered)
            return j.Category is null && j.Tier is null && !j.Organised && j.Parties.Count == 0 ? null : at;
        if (j.Category is not { } category) return $"{at}.category";
        if (j.Organised && category != PageCategory.ScamClaim) return $"{at}.organised";
        if (j.Tier != PageJudgments.Tier(category, j.Organised)) return $"{at}.tier";
        if (j.Parties.Count > PageJudgments.MaxParties || (category == PageCategory.None && j.Parties.Count > 0)) return $"{at}.parties";
        var text = Aml.Core.Shared.TextFolding.ForReading(page.Text!);
        static string N(int k) => k.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (j.Parties.Select((p, k) => (p, k)).FirstOrDefault(x => string.IsNullOrWhiteSpace(x.p.Name) || !PlatformCall.Written(x.p.Name, text)) is { p: not null } unwritten)
            return $"{at}.parties[{N(unwritten.k)}].name";
        var seen = new HashSet<(string, PagePartyKind)>();
        return j.Parties.Select((p, k) => (p, k)).FirstOrDefault(x => !seen.Add((x.p.Name.Trim(), x.p.Kind))) is { p: not null } twice ? $"{at}.parties[{N(twice.k)}]" : null;
    }

    private static InvalidDataException Lacks(string field) => new($"The platform's document lacks a valid {field}.");

    private static readonly string[] PersonLists = ["forms", "roles", "mentions", "identifiers", "statedBirthDates", "stageReasonCodes", "events"];

    // The first mandatory field of a receipt the page lacks, or holds in another form; null when it has them all.
    private static string? MissingFromReceipt(JsonElement page)
    {
        if (!Is(page, "url", JsonValueKind.String)) return "url";
        if (!page.TryGetProperty("status", out var s) || s.ValueKind != JsonValueKind.String || !StatusNames.Contains(s.GetString()!)) return "status";
        if (!Is(page, "requestedAt", JsonValueKind.String)) return "requestedAt";
        var status = s.GetString();
        if (status == "PENDING") return null;
        if (!Is(page, "fetchedAt", JsonValueKind.String)) return "fetchedAt";
        return status == "READ" || Is(page, "problem", JsonValueKind.String) ? null : "problem";
    }

    // The first mandatory field the document lacks, or holds in another form; null when it has them all.
    private static string? Missing(JsonElement document)
    {
        if (MissingFromReceipt(document) is { } lacking) return lacking;
        if (document.GetProperty("status").GetString() != "READ") return null;
        foreach (var field in new[] { "text", "contentHash" })
            if (!Is(document, field, JsonValueKind.String)) return field;
        if (!document.TryGetProperty("persons", out var persons) || persons.ValueKind != JsonValueKind.Array) return "persons";
        foreach (var person in persons.EnumerateArray())
            if (MissingFromPerson(person) is { } lacked) return lacked;
        return null;
    }

    // The first mandatory field a person of the document lacks, or holds in another form; null when it has them all.
    private static string? MissingFromPerson(JsonElement person)
    {
        if (person.ValueKind != JsonValueKind.Object) return "persons[]";
        foreach (var field in new[] { "profileKey", "name", "readBy" })
            if (!Is(person, field, JsonValueKind.String)) return "persons[]." + field;
        if (!person.TryGetProperty("stage", out var stage) || stage.ValueKind != JsonValueKind.String || !PlatformCall.StageNames.Contains(stage.GetString()!))
            return "persons[].stage";
        return PersonLists.FirstOrDefault(list => !Is(person, list, JsonValueKind.Array)) is { } list ? "persons[]." + list : null;
    }

    private static bool Is(JsonElement element, string property, JsonValueKind kind) => element.TryGetProperty(property, out var value) && value.ValueKind == kind;
}
