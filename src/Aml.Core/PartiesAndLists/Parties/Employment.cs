using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.PartiesAndLists.Parties;

public sealed record Employment(string Organization, string? Title, PartialDate? From, PartialDate? To);
