using System.ComponentModel;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PartiesAndLists.Profiles;

public sealed record ProfileRelationship(
    [property: Description("關係人的名單編號")] ProfileId ProfileId,
    [property: Description("關係人姓名或名稱")][property: Sensitivity(Sensitivity.Personal)] string Name,
    [property: Description("關係，依來源原文")] string Relation,
    [property: Description("是否為公司或組織")] bool IsEntity = false)
{
    internal bool IsEmployer() => Relation.Equals("Employer", StringComparison.OrdinalIgnoreCase);
}
