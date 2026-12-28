using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization.Identifications;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal readonly record struct NationalIds(bool SharesNumber, bool Conflict, bool Suspect)
{
    private const int MaterialDifference = 3;

    internal static NationalIds Of(ScreenedSubject subject, SourceProfile profile)
    {
        if (subject.IsEntity || !profile.IsPersonRecord) return default;
        var own = subject.Identification?.NationalId();
        var listed = (profile.Identifications ?? []).Where(d => d.IdentificationType.IsNationalId).Select(d => d.NationalId()).ToList();
        var suspect = ContradictsGender(own, subject.Gender)
            || listed.Exists(id => ContradictsGender(id, profile.Gender))
            || listed.Where(id => id is not null).Distinct().Skip(1).Any();
        if (own is not { } number) return new(false, false, suspect);
        var shares = profile.HoldsNumber(number);
        var conflict = !shares && listed.Count > 0 && listed.TrueForAll(id => id is { } other && AreMateriallyDifferent(number, other));
        return new(shares, conflict, suspect);
    }

    internal static bool AnotherNumberWouldConflict(ScreenedSubject subject, SourceProfile profile) =>
        !subject.IsEntity && profile.IsPersonRecord && subject.Identification?.NationalId() is not null
        && !(profile.Identifications ?? []).Any(d => d.IdentificationType.IsNationalId);

    internal static bool AreMateriallyDifferent(TaiwanNationalId one, TaiwanNationalId other) => one.DifferingPositions(other) >= MaterialDifference;

    private static bool ContradictsGender(TaiwanNationalId? id, Gender? stated) =>
        (id?.Gender, stated) is (Gender.Male, Gender.Female) or (Gender.Female, Gender.Male);
}
