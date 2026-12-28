using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.MatchWeights;

internal sealed record WeighedPair(MatchWeight Weight, IReadOnlyDictionary<EvidenceGroup, Evidence> Evidence, SourceProfile Profile, bool SuspectNationalIds,
    FellegiSunterParameters Parameters)
{
    internal bool BirthDateUncertain => Evidence.GetValueOrDefault(EvidenceGroup.DateOfBirth).IsAYearConversionApart() || BirthDateComparison.AreScattered(Profile);
}
