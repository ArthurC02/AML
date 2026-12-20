using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.PairEvidence.PairDates;

internal sealed record SuppliedBirth(PartialDate? Customer, IReadOnlyList<PartialDate> Profile)
{
    internal static SuppliedBirth Of(ScreenedSubject s, SourceProfile p) => new(s.DateOfBirth, p.DatesOfBirth);
}
