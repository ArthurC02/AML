using System.ComponentModel.DataAnnotations;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Contracts.PublicTextReading;

public sealed record LookupPersonsRequest([property: Required, MinLength(1), MaxLength(LookupPersonsRequest.MaxNameForms)] IReadOnlyList<string?>? NameForms,
    [property: Required, AllowedValues(LookupPersonsRequest.NaturalPerson, LookupPersonsRequest.LegalPerson)] string? SubjectKind = null,
    int? BirthYear = null,
    [property: AllowedValues(LookupPersonsRequest.Judgment, LookupPersonsRequest.WebPage)] IReadOnlyList<string?>? Sources = null,
    [property: Range(1, LookupPersonsRequest.MaxPageSize)] int? PageSize = null, string? PageToken = null)
{
    public const string NaturalPerson = "NATURAL_PERSON";

    public const string LegalPerson = "LEGAL_PERSON";

    public const string Judgment = "JUDGMENT";

    public const string WebPage = "WEB_PAGE";

    public const int MaxNameForms = 50;

    public const int MaxNameFormLength = 200;

    public const int EarliestBirthYear = PartialDate.EarliestYear;

    public const int MaxSources = 2;

    public const int MaxPageSize = 100;

    public const int MaxBytes = 64 * 1024;
}

public sealed record LookupPersonsResponse(bool Complete, IReadOnlyList<LookupIncompleteness> Incomplete, LookupCoverage Coverage,
    IReadOnlyList<LookedUpPerson> Persons, int LeftOut, string? NextPageToken = null)
{
    public static LookupPersonsResponse Of(PersonsFound found) =>
        new(found.Incomplete.Count == 0, found.Incomplete, found.Coverage, found.Persons, found.LeftOut, found.Next?.ToString());
}
