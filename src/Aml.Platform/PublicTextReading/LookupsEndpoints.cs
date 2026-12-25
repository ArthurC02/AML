using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Platform.Host;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Aml.Platform.PublicTextReading;

/// <summary>The body holds a customer's name forms and birth year: never logged, traced, stored or answered back.</summary>
public static class LookupsEndpoints
{
    public const string Tag = "Lookups";

    private static readonly string Fix = $"Send {{\"nameForms\": [\"…\"], \"subjectKind\": \"{LookupPersonsRequest.NaturalPerson}\", \"birthYear\": 1980, \"sources\": [\"{LookupPersonsRequest.Judgment}\"], "
        + $"\"pageSize\": {LookupPersonsRequest.MaxPageSize}, \"pageToken\": \"…\"}}: 1 to {LookupPersonsRequest.MaxNameForms} name forms, none blank, "
        + $"each at most {LookupPersonsRequest.MaxNameFormLength} characters, a subjectKind of {LookupPersonsRequest.NaturalPerson} or {LookupPersonsRequest.LegalPerson}, a birth year from "
        + $"{LookupPersonsRequest.EarliestBirthYear} to this year, or none, sources of {LookupPersonsRequest.Judgment} and {LookupPersonsRequest.WebPage}, or none for both, a pageSize of 1 to {LookupPersonsRequest.MaxPageSize}, "
        + $"or none for {LookupPersonsRequest.MaxPageSize}, a pageToken only as the nextPageToken of the answer before, and no other field.";

    /// <summary>For a host with AddPersonLookup.</summary>
    public static void MapLookups(this IEndpointRouteBuilder app) => app.MapPost("/v1/lookups", LookupPersonsAsync)
        .Accepts<LookupPersonsRequest>("application/json")
        .WithSummary("Look up the persons of the public documents the platform holds by name; nothing of the request kept")
        .WithDescription($"The documents are court judgments ({LookupPersonsRequest.Judgment}), collected on a schedule, and web pages ({LookupPersonsRequest.WebPage}), the news submitted before by its URL and kept. "
            + $"The body is {{nameForms, subjectKind, birthYear?, sources?, pageSize?, pageToken?}}: 1 to {LookupPersonsRequest.MaxNameForms} name forms of at most {LookupPersonsRequest.MaxNameFormLength} characters each, "
            + $"whether they are of a {LookupPersonsRequest.NaturalPerson} or a {LookupPersonsRequest.LegalPerson}, "
            + "optionally a birth year (the year only, sent only for a customer whose full date of birth is known), the sources to look in (absent: both), how many persons one answer holds "
            + $"(1 to {LookupPersonsRequest.MaxPageSize}, absent {LookupPersonsRequest.MaxPageSize}) and the nextPageToken of the answer before; nothing else is sent but the request id. A person is found when "
            + "one of the names the document writes of them, none masked, is one of the request's but for case, accents, word order and variant characters (simplified as Traditional). "
            + $"Legal persons are not looked up yet: a valid request for one is 422 {PersonLookupCodes.KindNotSupported}, nothing searched, which is not an answer that nothing was found. "
            + "The answer, with schemaVersion 1, gives complete, true exactly when incomplete is empty; incomplete, why a person missing from the answer is not known to be absent, each code "
            + "once, in this order: MORE_PAGES (nextPageToken is given), JUDGMENTS_NOT_COLLECTED (judgments were asked for and no day's have all been collected and read), INDEX_ROW_UNREADABLE (a row of the "
            + "index could not be read), PAGE_NOT_READ (a document the name was found on holds no reading now: being read again, failed, refused or gone) and JUDGMENTS_NOT_READ (coverage counts judgments not read); "
            + "coverage, when the read of the index began (indexReadAt) and, left out when judgments were not asked for or no day's have all been collected and read by then, judgments: the days collected (from, through), "
            + "how many judgments of those days could not be read (notRead), whom they name not being found, and which kinds (V civil, M criminal, A administrative, P disciplinary, C constitutional) and "
            + "courts (three letters each, an empty list being every court) are collected: whoever is named only in a judgment of another kind or court was not looked for; persons, each with its "
            + "document's facts (no text; a judgment's with its judgmentId) and the person as read there (stated values, identifiers with an ID number masked, legal stage with each reader's answer and quote), "
            + "in the order of the documents' ids, which shows nothing of a comparison; leftOut, how many persons of the documents this answer covers "
            + "were not returned because every value stated of them is three or more years from the birth year; and nextPageToken, absent on the last answer. "
            + "A person in doubt is returned: no full name form, a published ID number, nothing stated, an age with no publication day to count from. Without a birth year nobody is "
            + "left out. The next answer comes for the same request with pageToken set to nextPageToken, a position among the documents that holds nothing of the request. "
            + $"One answer reads at most {PersonLookup.MaxPages} documents, so it can hold fewer persons than pageSize, or none, and still give a nextPageToken. "
            + "The lookup is complete when its last answer is and no answer before it names another cause than MORE_PAGES; it then misses nobody who was on a document held from the earliest indexReadAt of its answers "
            + "to the last of them; one of a document read again between two answers can come twice, or count twice in leftOut, whose sum over the answers is so an upper bound. Of web pages it speaks only of those submitted and read before, never of the news there is. "
            + "The index of names is read anew when it is over five minutes old, so a document stored in the last five minutes may be missing; "
            + "nothing of the request is kept, logged or traced but the request id. A missing or empty list, a blank or too long form, too many forms, a missing subjectKind, a subjectKind or source that is no such value, "
            + "a year or pageSize out of range, or a pageToken of another shape is "
            + "INVALID_REQUEST naming the parameter, never its value; a body that is not readable JSON (MALFORMED) or has another field than these, matched by case (UNKNOWN_FIELD), is INVALID_REQUEST with a fixed detail, a body over "
            + $"{LookupPersonsRequest.MaxBytes} bytes is HTTP_ERROR (413), and a body that is not "
            + "application/json is HTTP_ERROR (415). When the index cannot be read the answer is 503 LOOKUP_NOT_READY, before the body is read, whatever it holds, and never from an older index.")
        .ProducesBodyProblems(StatusCodes.Status422UnprocessableEntity, StatusCodes.Status503ServiceUnavailable)
        .WithName("lookupPersons")
        .WithTags(Tag)
        .WithMetadata(new RequestSizeLimitAttribute(LookupPersonsRequest.MaxBytes));

    private static async Task<Results<Ok<LookupPersonsResponse>, ProblemHttpResult>> LookupPersonsAsync(PersonLookup lookup, TimeProvider clock, HttpRequest http, CancellationToken ct)
    {
        try
        {
            // First, so that the body is not held while the index is read.
            await lookup.ReadyAsync(ct);
            return await AnswerAsync(lookup, clock, http, ct);
        }
        catch (PersonIndexUnavailableException)
        {
            return ProblemResponses.Of(StatusCodes.Status503ServiceUnavailable, PersonLookupCodes.NotReady, "The index of names could not be read.",
                "Send the same request again later.", new { problem = PersonLookupCodes.NotReady });
        }
    }

    private static async Task<Results<Ok<LookupPersonsResponse>, ProblemHttpResult>> AnswerAsync(PersonLookup lookup, TimeProvider clock, HttpRequest http, CancellationToken ct)
    {
        var (request, refused) = await RequestBody.ReadAsync<LookupPersonsRequest>(http, Fix, ct);
        if (refused is not null) return refused;
        if (Errors(request, clock.GetUtcNow().Year) is { Count: > 0 } errors)
            return ProblemResponses.Of(ProblemResponses.InvalidRequest, "The request cannot be looked up.", Fix, [.. errors]);
        if (request!.SubjectKind == LookupPersonsRequest.LegalPerson)
            return ProblemResponses.Of(StatusCodes.Status422UnprocessableEntity, PersonLookupCodes.KindNotSupported, "Legal persons are not looked up yet; nothing was searched.",
                "Do not send a legal person: they are not looked up yet, and this is not an answer that nothing was found.", new { parameter = "subjectKind", problem = PersonLookupCodes.KindNotSupported });
        return TypedResults.Ok(LookupPersonsResponse.Of(await lookup.FindAsync(Sought(request), ct)));
    }

    private static PersonsSought Sought(LookupPersonsRequest request) => new([.. request.NameForms!.Select(f => f!)], request.BirthYear,
        request.Sources is null ? [DocumentSource.Judgment, DocumentSource.WebPage] : [.. request.Sources.Select(s => Source(s)!.Value)],
        request.PageSize ?? LookupPersonsRequest.MaxPageSize, Position(request.PageToken));

    private static DocumentSource? Source(string? text) => text switch
    {
        LookupPersonsRequest.Judgment => DocumentSource.Judgment,
        LookupPersonsRequest.WebPage => DocumentSource.WebPage,
        _ => null,
    };

    private static LookupPosition? Position(string? token) => token is not null && LookupPosition.TryParse(token, out var position) ? position : null;

    // Never a value of the request.
    private static List<object> Errors(LookupPersonsRequest? request, int thisYear)
    {
        List<object> errors = [.. Listed("nameForms", request?.NameForms ?? [], LookupPersonsRequest.MaxNameForms, Broken)];
        if (Kind(request?.SubjectKind) is { } kind) errors.Add(new { parameter = "subjectKind", problem = kind });
        if (request?.BirthYear is { } year && (year < LookupPersonsRequest.EarliestBirthYear || year > thisYear)) errors.Add(new { parameter = "birthYear", problem = "RANGE" });
        if (request?.Sources is { } sources) errors.AddRange(Listed("sources", sources, LookupPersonsRequest.MaxSources, s => string.IsNullOrWhiteSpace(s) ? "MISSING" : Source(s) is null ? "MALFORMED" : null));
        if (request?.PageSize is < 1 or > LookupPersonsRequest.MaxPageSize) errors.Add(new { parameter = "pageSize", problem = "RANGE" });
        if (request?.PageToken is { } token && Position(token) is null) errors.Add(new { parameter = "pageToken", problem = "MALFORMED" });
        return errors;
    }

    private static IEnumerable<object> Listed(string parameter, IReadOnlyList<string?> values, int most, Func<string?, string?> broken)
    {
        if (values.Count == 0) return [new { parameter, problem = "MISSING" }];
        if (values.Count > most) return [new { parameter, problem = "COUNT" }];
        return values.Select((value, i) => (Parameter: $"{parameter}[{i}]", Problem: broken(value))).Where(v => v.Problem is not null).Select(v => new { parameter = v.Parameter, problem = v.Problem });
    }

    private static string? Kind(string? kind) =>
        string.IsNullOrWhiteSpace(kind) ? "MISSING" : kind is LookupPersonsRequest.NaturalPerson or LookupPersonsRequest.LegalPerson ? null : "MALFORMED";

    private static string? Broken(string? form) =>
        string.IsNullOrWhiteSpace(form) ? "MISSING" : form.Length > LookupPersonsRequest.MaxNameFormLength ? "SIZE" : null;
}
