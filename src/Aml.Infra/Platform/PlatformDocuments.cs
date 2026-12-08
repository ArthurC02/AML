using System.Net;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Core.Screening;

namespace Aml.Infra.Platform;

/// <summary>The body of <c>POST /v1/documents</c> (<c>readUrl</c>): the URL, nothing else.</summary>
public sealed record ReadUrlRequest(string? Url);

/// <summary>The answer of <c>readUrl</c> and <c>getDocument</c>: the page as the platform stores it, without the platform's
/// job id and batch id, which mean nothing to the bank's job table.</summary>
public sealed record DocumentResponse(int SchemaVersion, PageRecord Document)
{
    /// <summary>The shape this build writes and reads; any other is refused, not half-read. 2: the page gained its judgment.</summary>
    public const int CurrentSchemaVersion = 2;
}

/// <summary>
/// The bank side's client of the platform's <c>readUrl</c> and <c>getDocument</c> (platform-contract.md), the received pages
/// in the platform mode: the URL travels in the body of <c>POST /v1/documents</c>, the page id in the path of
/// <c>GET /v1/documents/{pageId}</c>, and nothing else of the bank's leaves; the request, the timeout and the error mapping
/// are <see cref="PlatformNewsStageReadings"/>'s (<see cref="PlatformCall"/>, same HttpClient and handler). Every answer is
/// checked before use: a missing or unknown value refuses the whole answer, nothing is defaulted. The page comes back with
/// no job id and no batch id: its job ran on the platform.
/// </summary>
/// <param name="observe">Told the operation (<c>readUrl</c>, <c>getDocument</c>), the HTTP status (null with none) and the elapsed time of every call.</param>
public sealed class PlatformDocuments(HttpClient http, TimeSpan timeout, TimeProvider clock, Action<string, int?, TimeSpan>? observe = null) : IReceivedPages
{
    public const string ReadUrl = "readUrl";
    public const string GetDocument = "getDocument";

    private const string Path = "v1/documents";

    private static readonly HashSet<string> StatusNames = [.. Enum.GetNames<PageStatus>().Select(JsonNamingPolicy.SnakeCaseUpper.ConvertName)];

    /// <exception cref="PlatformUnavailableException">As for readText: unreachable, past the timeout, 5xx, 408, 429, a success that is not JSON.</exception>
    /// <exception cref="PlatformRequestRejectedException">Any other status that is not success.</exception>
    /// <exception cref="InvalidDataException">An answer that is not the contract's (<see cref="Document"/>), or a 200 with a page
    /// still PENDING, a 202 with one that is not.</exception>
    public async Task<(PageRecord Page, bool Queued)> SubmitAsync(string canonicalUrl, CancellationToken ct)
    {
        using var message = PlatformCall.Request(HttpMethod.Post, Path, JsonSerializer.Serialize(new ReadUrlRequest(canonicalUrl), PlatformCall.Outbound));
        var (status, answer) = await PlatformCall.SendAsync(http, message, timeout, clock, Observer(ReadUrl), ct).ConfigureAwait(false);
        using var document = answer!;
        if (status is not (HttpStatusCode.OK or HttpStatusCode.Accepted))
            throw new InvalidDataException($"The platform answered readUrl with {(int)status}; the contract answers 200 or 202.");
        var page = Document(document, PageUrl.PageId(canonicalUrl));
        var queued = status == HttpStatusCode.Accepted;
        if (queued != (page.Status == PageStatus.Pending))
            throw new InvalidDataException(queued ? "The platform answered 202 with a page that is not PENDING." : "The platform answered 200 with a page still PENDING.");
        return (page, queued);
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
        var (status, answer) = await PlatformCall.SendAsync(http, message, timeout, clock, Observer(GetDocument), ct, notFoundIsAnswer: true).ConfigureAwait(false);
        if (answer is null) return null;
        using var document = answer;
        if (status != HttpStatusCode.OK) throw new InvalidDataException($"The platform answered getDocument with {(int)status}; the contract answers 200 or 404.");
        return Document(document, pageId);
    }

    /// <summary>The pages one Case or one batch submission names, one <c>getDocument</c> after another, all within one overall
    /// <c>timeout</c> (Platform:TimeoutSeconds), not one each: a submission naming many pages against a slow platform is
    /// <see cref="PlatformUnavailableException"/> once that time is spent, the rest never asked.</summary>
    public async Task<IReadOnlyList<PageRecord?>> GetAllAsync(IReadOnlyList<string> pageIds, CancellationToken ct)
    {
        using var deadline = new CancellationTokenSource(timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        var pages = new List<PageRecord?>(pageIds.Count);
        try
        {
            foreach (var id in pageIds) pages.Add(await GetAsync(id, linked.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new PlatformUnavailableException("The platform did not answer for the named pages within the timeout.", e);
        }
        return pages;
    }

    private Action<int?, TimeSpan>? Observer(string operation) => observe is null ? null : (status, elapsed) => observe(operation, status, elapsed);

    /// <summary>
    /// The page of an answer, checked before use. On the wire: schemaVersion 1; a document with the page id asked for, its URL,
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
        if (!document.TryGetProperty("pageId", out var id) || id.ValueKind != JsonValueKind.String) throw Lacks("pageId");
        if (id.GetString() != pageId) throw new InvalidDataException("The platform answered with another page than the one asked for.");
        if (Missing(document) is { } field) throw Lacks(field);
        if (PlatformCall.Absent(answer.RootElement, typeof(DocumentResponse)) is { } absent) throw new InvalidDataException($"The platform's document lacks a valid {absent}.");
        var page = PlatformCall.Read<DocumentResponse>(answer, "document")?.Document ?? throw Lacks("document");
        if (page.PageId != pageId) throw new InvalidDataException("The platform answered with another page than the one asked for.");
        if ((PlatformCall.Invalid(page, "$.document") ?? Unfaithful(page) ?? JudgmentUnfaithful(page)) is { } at) throw new InvalidDataException($"The platform's document holds no valid value at {at}.");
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
    private static string? Unfaithful(PageRecord page)
    {
        static string N(int i) => i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (page.Status != PageStatus.Read) return null;
        if (page.Text!.Length > ReadTextItem.MaxTextLength) return "$.document.text";
        var text = Aml.Core.Shared.TextFolding.ForReading(page.Text);
        bool Within(int at, int length) => at >= 0 && length >= 0 && at <= text.Length - length;
        foreach (var (p, i) in page.Persons!.Select((x, i) => (x, i)))
        {
            var at = $"$.document.persons[{N(i)}]";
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
            return $"$.document.otherEvents[{N(other.k)}].at";
        return PlatformCall.EventsUnfaithful((page.OtherEvents ?? []).Select(e => e.Event), text, "$.document.otherEvents")
            ?? PlatformCall.ModelUnfaithful(page.Model, text, "$.document.model");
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
    private static string? JudgmentUnfaithful(PageRecord page)
    {
        const string at = "$.document.judgment";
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

    // The first mandatory field the document lacks, or holds in another form; null when it has them all.
    private static string? Missing(JsonElement document)
    {
        if (!Is(document, "url", JsonValueKind.String)) return "url";
        if (!document.TryGetProperty("status", out var s) || s.ValueKind != JsonValueKind.String || !StatusNames.Contains(s.GetString()!)) return "status";
        if (!Is(document, "requestedAt", JsonValueKind.String)) return "requestedAt";
        var status = s.GetString();
        if (status == "PENDING") return null;
        if (!Is(document, "fetchedAt", JsonValueKind.String)) return "fetchedAt";
        if (status != "READ") return Is(document, "problem", JsonValueKind.String) ? null : "problem";
        foreach (var field in new[] { "text", "contentHash" })
            if (!Is(document, field, JsonValueKind.String)) return field;
        if (!document.TryGetProperty("persons", out var persons) || persons.ValueKind != JsonValueKind.Array) return "persons";
        foreach (var person in persons.EnumerateArray())
        {
            if (person.ValueKind != JsonValueKind.Object) return "persons[]";
            foreach (var field in new[] { "profileKey", "name", "readBy" })
                if (!Is(person, field, JsonValueKind.String)) return "persons[]." + field;
            if (!person.TryGetProperty("stage", out var stage) || stage.ValueKind != JsonValueKind.String || !PlatformCall.StageNames.Contains(stage.GetString()!))
                return "persons[].stage";
            if (PersonLists.FirstOrDefault(list => !Is(person, list, JsonValueKind.Array)) is { } list) return "persons[]." + list;
        }
        return null;
    }

    private static bool Is(JsonElement element, string property, JsonValueKind kind) => element.TryGetProperty(property, out var value) && value.ValueKind == kind;
}
