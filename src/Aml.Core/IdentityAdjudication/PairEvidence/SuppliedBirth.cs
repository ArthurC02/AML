using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal sealed record SuppliedBirth(PartialDate? Customer, IReadOnlyList<PartialDate> Profile)
{
    internal static SuppliedBirth Of(ScreenedSubject s, SourceProfile p) => new(s.DateOfBirth, p.DatesOfBirth);
}
