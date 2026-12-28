using Aml.Core.SharedKernel;

namespace Aml.Core.PartiesAndLists.Parties;

public sealed record Address(string Role, string Raw, string? Normalized, string? Country, string? Detail = null)
{
    public bool IsPostalCodeOnly => Detail == Findings.PostalCodeOnly;

    public bool Conflict { get; init; }
}
