using System.ComponentModel;

namespace Aml.Core.IdentityAdjudication;

public sealed record MatchWeight(
    [property: Description("參數集版本")] string ParameterVersion,
    [property: Description("各項權重的總和（bit）；不是機率")] double Total,
    [property: Description("每個比對到的證據群組一項，依證據群組順序；重述同一事實的項目列出但不計")] IReadOnlyList<MatchWeightTerm> Terms);
