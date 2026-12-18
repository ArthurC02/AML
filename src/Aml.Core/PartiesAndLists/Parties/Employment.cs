using Aml.Core.SharedKernel;

namespace Aml.Core.PartiesAndLists.Parties;

public sealed record Employment(string Organization, string? Title, PartialDate? From, PartialDate? To);
