using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public sealed record PersonAsked(IReadOnlyList<string> NameForms, int? BirthYear);

public interface IJudgmentLookup
{
    Task<JudgmentsFound> FindAsync(PersonAsked person, IReadOnlySet<JudgmentId> held, int most, CancellationToken ct);
}

public sealed record JudgmentsFound(IReadOnlyList<JudgmentId> Judgments, int LeftOut, IReadOnlyList<LookupIncompleteness> Incomplete, LookupCoverage Coverage);
