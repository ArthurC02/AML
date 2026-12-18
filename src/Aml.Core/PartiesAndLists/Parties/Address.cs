using Aml.Core.SharedKernel;

namespace Aml.Core.PartiesAndLists.Parties;

public sealed record Address(string Role, string Raw, string? Normalized, string? Country, ValueState State = ValueState.Present, string? Detail = null)
{
    public bool Conflict { get; init; }
}
