using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel;

namespace Aml.Tests;

internal static class IdentityResults
{
    public static readonly MatchWeight Weight = new("fs-test", 0, []);
    public static readonly IReadOnlyDictionary<EvidenceGroup, Evidence> NoEvidence = new Dictionary<EvidenceGroup, Evidence>();

    public static IdentityResult Of(IdentityDecision decision, int? row = null, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence = null) => decision switch
    {
        IdentityDecision.Match => IdentityResult.MatchedDirectly(evidence ?? NoEvidence, IdentityBasis.DirectDocument),
        IdentityDecision.NoMatch => Undecided(evidence).ExcludedByWeight(Weight),
        IdentityDecision.ProbableMatch => Undecided(evidence, row ?? Stage3Rows.UniqueIdentifier),
        _ => Undecided(evidence, row ?? Stage3Rows.NoSupport),
    };

    public static IdentityResult Undecided(IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence = null, int row = Stage3Rows.NoSupport) =>
        IdentityResult.AtStage3(evidence ?? NoEvidence, row, [Stage3Rows.CodeOf(row)!]);
}
