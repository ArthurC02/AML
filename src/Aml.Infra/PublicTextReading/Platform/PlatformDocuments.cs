using System.Net;
using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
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

    private static readonly HashSet<string> StatusNames = [.. Enum.GetNames<PageStatus>().Select(JsonNamingPolicy.SnakeCaseUpper.ConvertName)];

    /// <summary>All chunks within one timeout.</summary>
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

    /// <summary>Counted from when a line's read starts, not while the caller holds a page. The platform writes a heartbeat every
    /// <see cref="GetDocumentsRequest.HeartbeatInterval"/>, so a silent answer is a stalled one.</summary>
    public static readonly TimeSpan IdleBound = TimeSpan.FromSeconds(30);

    /// <summary>Two bounds: <see cref="IdleBound"/> a line, and the wait plus Platform:TimeoutSeconds for the whole read. Unreachable,
    /// cut off, a bound passed, 5xx, 408, 429, another media type or an unparseable line is <see cref="PlatformUnavailableException"/>;
    /// another 4xx <see cref="PlatformRequestRejectedException"/>; a line breaking the contract <see cref="InvalidDataException"/>; the
    /// caller's own cancellation passes as itself.</summary>
    public async IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<string> pageIds, TimeSpan wait,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        if (wait < TimeSpan.Zero || wait > TimeSpan.FromSeconds(GetDocumentsRequest.MaxWaitSeconds)) throw new ArgumentOutOfRangeException(nameof(wait));
        // A part of a second is the caller's error, never dropped.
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

    private async IAsyncEnumerable<SettledPage> PagesAsync(StreamReader reader, HashSet<string> asked, CancellationTokenSource idle,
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

    private (bool Ended, SettledPage? Page) Line(string? text, HashSet<string> asked, HashSet<string> yielded)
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

    /// <summary>Every page is tried, so one that fails leaves none of the others unreleased; the first failure is thrown after.</summary>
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

    private async Task ReleaseAsync(string pageId, CancellationToken ct)
    {
        using var message = PlatformCall.Request(HttpMethod.Delete, $"{Path}/{pageId}");
        var (status, answer) = await PlatformCall.SendAsync(http, message, timeout, clock, Observer(ReleaseDocument), ct, bodilessAnswer: HttpStatusCode.NoContent).ConfigureAwait(false);
        answer?.Dispose();
        if (status != HttpStatusCode.NoContent) throw new InvalidDataException($"The platform answered releaseDocument with {(int)status}; the contract answers 204.");
    }

    private Action<int?, TimeSpan>? Observer(string operation) => observe is null ? null : (status, elapsed) => observe(operation, status, elapsed);

    // Never a rule: the bank sends canonical URLs only. Read strictly: a text or reading in a receipt refuses the answer.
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

    // Checked on the wire (every mandatory value: a value type left out would read as its default), then read strictly and the
    // page itself checked. Each person's key is the bank's own, never taken from the platform.
    private PageRecord Document(JsonDocument answer, string pageId)
    {
        PlatformCall.RequireSchemaVersion(answer.RootElement, DocumentResponse.CurrentSchemaVersion);
        if (!answer.RootElement.TryGetProperty("document", out var document) || document.ValueKind != JsonValueKind.Object) throw Lacks("document");
        Shape(document, pageId, Missing);
        if (PlatformCall.Absent(answer.RootElement, typeof(DocumentResponse)) is { } absent) throw new InvalidDataException($"The platform's document lacks a valid {absent}.");
        var page = PlatformCall.Read<DocumentResponse>(answer, "document")?.Document ?? throw Lacks("document");
        return Checked(page, pageId, "$.document");
    }

    private static void Shape(JsonElement page, string pageId, Func<JsonElement, string?> missing)
    {
        if (page.ValueKind != JsonValueKind.Object) throw Lacks("document");
        if (!page.TryGetProperty("pageId", out var id) || id.ValueKind != JsonValueKind.String) throw Lacks("pageId");
        if (id.GetString() != pageId) throw new InvalidDataException("The platform answered with another page than the one asked for.");
        if (missing(page) is { } field) throw Lacks(field);
    }

    private PageRecord Checked(PageRecord page, string pageId, string path)
    {
        if (page.PageId != pageId) throw new InvalidDataException("The platform answered with another page than the one asked for.");
        if ((PlatformCall.Invalid(page, path) ?? Unfaithful(page, path) ?? JudgmentUnfaithful(page, path)) is { } at) throw new InvalidDataException($"The platform's document holds no valid value at {at}.");
        if (PageUrl.Read(page.Url).Canonical != page.Url || PageUrl.PageId(page.Url) != pageId) throw Lacks("url");
        // A SHA-256 of the fetched body, as the fetcher writes it; the bank cannot recompute it, it never sees those bytes.
        if (page.ContentHash is { } hash && !(hash.Length == 64 && hash.All(char.IsAsciiHexDigitLower))) throw Lacks("contentHash");
        if (!PublishedAsRead(page)) throw Lacks("publishedOn");
        return page with { Persons = page.Persons?.Select((p, i) => p with { ProfileKey = PageReadings.PersonKey(pageId, i + 1) }).ToList() };
    }

    // As PageReadings.Published gives them: a date without its source would be weighed as a publication the platform never read.
    private static bool PublishedAsRead(PageRecord page) => page.Status == PageStatus.Read
        ? page.PublishedOnSource is { } source && (source == PublicationSource.Missing) == (page.PublishedOn is null)
            && (page.PublishedOn is not { } on || on.IsRealPublicationDate(DateOnly.FromDateTime(page.FetchedAt!.Value.UtcDateTime.AddHours(14))))
        : page.PublishedOn is null && page.PublishedOnSource is null;

    // The path of the first value of a READ page its reading cannot have given from its text (in its reading fold); a name
    // may be the merged masked form of one of the forms, as a models' entity is named.
    private string? Unfaithful(PageRecord page, string path)
    {
        static string N(int i) => i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (page.Status != PageStatus.Read) return null;
        if (page.Text!.Length > ReadTextItem.MaxTextLength) return $"{path}.text";
        var text = Aml.Core.SharedKernel.TextFolding.ForReading(page.Text);
        bool Within(int at, int length) => at >= 0 && length >= 0 && at <= text.Length - length;
        foreach (var (p, i) in page.Persons!.Select((x, i) => (x, i)))
        {
            var at = $"{path}.persons[{N(i)}]";
            if (p.Forms.Select((f, k) => (f, k)).FirstOrDefault(x => string.IsNullOrWhiteSpace(x.f) || !ReadingFaithfulness.Written(x.f, text)) is { f: not null } form)
                return $"{at}.forms[{N(form.k)}]";
            if (string.IsNullOrWhiteSpace(p.Name) || !(ReadingFaithfulness.Written(p.Name, text) || p.Forms.Any(f => Aml.Core.SharedKernel.Normalization.CjkText.MaskedForm(f) == p.Name)))
                return $"{at}.name";
            if (p.Mentions.Select((m, k) => (m, k)).FirstOrDefault(x => x.m.Length < 1 || !Within(x.m.At, x.m.Length) || !p.Forms.Contains(text.Substring(x.m.At, x.m.Length)))
                is { m: not null } mention)
                return $"{at}.mentions[{N(mention.k)}]";
            if (p.Identifiers.Select((d, k) => (d, k)).FirstOrDefault(x => x.d.At is { } a
                && !(x.d.Text is { Length: > 0 } t && Within(a, t.Length) && string.CompareOrdinal(text, a, t, 0, t.Length) == 0)) is { d: not null } identifier)
                return $"{at}.identifiers[{N(identifier.k)}].at";
            if (p.Events.Select((e, k) => (e, k)).FirstOrDefault(x => x.e.At is { } a && !Within(a, 1)) is { e: not null } located)
                return $"{at}.events[{N(located.k)}].at";
            if ((ReadingFaithfulness.StageUnfaithful(p.StageBasis, p.StageReasonCodes, p.StageReaders, [page.Text], $"{at}.stageBasis", $"{at}.stageReasonCodes", $"{at}.stageReaders", knownCode)
                ?? ReadingFaithfulness.EventsUnfaithful(p.Events.Select(e => e.Event), text, $"{at}.events")) is { } wrong)
                return wrong;
        }
        if ((page.OtherEvents ?? []).Select((e, k) => (e, k)).FirstOrDefault(x => x.e.At is { } a && !Within(a, 1)) is { e: not null } other)
            return $"{path}.otherEvents[{N(other.k)}].at";
        return ReadingFaithfulness.EventsUnfaithful((page.OtherEvents ?? []).Select(e => e.Event), text, $"{path}.otherEvents")
            ?? ReadingFaithfulness.ModelUnfaithful(page.Model, text, $"{path}.model");
    }

    // The path of the first value PageJudgments.JudgeAsync cannot have given (external-sources.md#page-judgment).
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
        var text = Aml.Core.SharedKernel.TextFolding.ForReading(page.Text!);
        static string N(int k) => k.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (j.Parties.Select((p, k) => (p, k)).FirstOrDefault(x => string.IsNullOrWhiteSpace(x.p.Name) || !ReadingFaithfulness.Written(x.p.Name, text)) is { p: not null } unwritten)
            return $"{at}.parties[{N(unwritten.k)}].name";
        var seen = new HashSet<(string, PagePartyKind)>();
        return j.Parties.Select((p, k) => (p, k)).FirstOrDefault(x => !seen.Add((x.p.Name.Trim(), x.p.Kind))) is { p: not null } twice ? $"{at}.parties[{N(twice.k)}]" : null;
    }

    private static InvalidDataException Lacks(string field) => new($"The platform's document lacks a valid {field}.");

    private static readonly string[] PersonLists = ["forms", "roles", "mentions", "identifiers", "statedBirthDates", "stageReasonCodes", "events"];

    // The first mandatory field the element lacks, or holds in another form (here and below).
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

    private static string? MissingFromPerson(JsonElement person)
    {
        if (person.ValueKind != JsonValueKind.Object) return "persons[]";
        foreach (var field in new[] { "profileKey", "name", "readBy" })
            if (!Is(person, field, JsonValueKind.String)) return "persons[]." + field;
        if (!person.TryGetProperty("stage", out var stage) || stage.ValueKind != JsonValueKind.String || !ReadingFaithfulness.StageNames.Contains(stage.GetString()!))
            return "persons[].stage";
        return PersonLists.FirstOrDefault(list => !Is(person, list, JsonValueKind.Array)) is { } list ? "persons[]." + list : null;
    }

    private static bool Is(JsonElement element, string property, JsonValueKind kind) => element.TryGetProperty(property, out var value) && value.ValueKind == kind;
}
