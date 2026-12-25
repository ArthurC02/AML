using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IJudgmentLookup
{
    Task<JudgmentsFound> FindAsync(IReadOnlyList<string> nameForms, int? birthYear, IReadOnlySet<JudgmentId> held, int most, CancellationToken ct);
}

public sealed record JudgmentsFound(IReadOnlyList<JudgmentId> Judgments, int LeftOut, IReadOnlyList<LookupIncompleteness> Incomplete, LookupCoverage Coverage);
