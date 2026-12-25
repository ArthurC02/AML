using System.ComponentModel.DataAnnotations;
using Aml.Core.PublicTextReading.Lookups;

namespace Aml.Contracts.PublicTextReading;

/// <summary>SubjectKind and Sources are text, so that a value that is none of theirs is refused by its parameter's name.</summary>
public sealed record LookupPersonsRequest(IReadOnlyList<string?>? NameForms,
    [property: AllowedValues(LookupPersonsRequest.NaturalPerson, LookupPersonsRequest.LegalPerson)] string? SubjectKind = null,
    int? BirthYear = null,
    [property: AllowedValues(LookupPersonsRequest.Judgment, LookupPersonsRequest.WebPage)] IReadOnlyList<string?>? Sources = null,
    int? PageSize = null, string? PageToken = null)
{
    public const string NaturalPerson = "NATURAL_PERSON";

    public const string LegalPerson = "LEGAL_PERSON";

    public const string Judgment = "JUDGMENT";

    public const string WebPage = "WEB_PAGE";

    public const int MaxNameForms = 50;

    public const int MaxNameFormLength = 200;

    public const int EarliestBirthYear = 1800;

    public const int MaxSources = 2;

    public const int MaxPageSize = 100;

    /// <summary>50 forms of 200 characters, each at most 6 bytes (an escape, 張), are 60,000; the rest is quotes, commas, names, the
    /// sources and the token.</summary>
    public const int MaxBytes = 64 * 1024;
}

/// <summary>Unless Complete, which is Incomplete empty, nobody may be taken as not there.</summary>
public sealed record LookupPersonsResponse(int SchemaVersion, bool Complete, IReadOnlyList<LookupIncompleteness> Incomplete, LookupCoverage Coverage,
    IReadOnlyList<LookedUpPerson> Persons, int LeftOut, string? NextPageToken = null)
{
    public const int CurrentSchemaVersion = 1;

    public static LookupPersonsResponse Of(PersonsFound found) =>
        new(CurrentSchemaVersion, found.Incomplete.Count == 0, found.Incomplete, found.Coverage, found.Persons, found.LeftOut, found.Next?.ToString());
}
