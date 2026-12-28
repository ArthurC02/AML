using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Identifications;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal static class NationalIdComparison
{
    internal const int MaterialDifference = 3;

    internal static bool IsMateriallyDifferent(this TaiwanNationalId id, TaiwanNationalId other) => id.DifferingPositions(other) >= MaterialDifference;

    internal static NationalIds CompareNationalIds(ScreenedSubject s, SourceProfile p)
    {
        if (s.IsEntity || !p.IsPersonRecord) return default;
        var own = s.Identification is { } doc ? NationalId(doc) : null;
        var ids = ProfileNationalIds(p);
        var suspect = own is not null && ContradictsGender(own.Value, s.Gender)
            || ids.Exists(id => id is not null && ContradictsGender(id.Value, p.Gender))
            || ids.Where(id => id is not null).Distinct().Skip(1).Any();
        if (own is null) return new(false, false, suspect);
        var customer = own.Value;
        var shares = ProfileContainsNumber(p, customer);
        var conflict = !shares && ids.Count > 0 && ids.TrueForAll(id => id is not null && customer.IsMateriallyDifferent(id.Value));
        return new(shares, conflict, suspect);
    }

    internal static bool NationalIdConflictWouldApply(ScreenedSubject s, SourceProfile p) =>
        !s.IsEntity && p.IsPersonRecord && s.Identification is { } own && NationalId(own) is not null
        && !(p.Identifications ?? []).Any(d => d.IdentificationType.IsNationalId);

    private static List<TaiwanNationalId?> ProfileNationalIds(SourceProfile p) =>
        (p.Identifications ?? []).Where(d => d.IdentificationType.IsNationalId).Select(NationalId).ToList();

    private static bool ProfileContainsNumber(SourceProfile p, TaiwanNationalId own) =>
        (p.Identifications ?? []).Any(d => own.IsWrittenIn(d.Number))
        || (p.OtherIdentifiers ?? []).Any(id => own.IsWrittenIn(id.Number));

    private static bool ContradictsGender(TaiwanNationalId id, Gender? stated) =>
        (id.Gender, stated) is (Gender.Male, Gender.Female) or (Gender.Female, Gender.Male);

    private static TaiwanNationalId? NationalId(PartyIdentification d) =>
        d.IdentificationType.IsNationalId && d.ComparedCountry() == CountryCode.Taiwan ? TaiwanNationalId.Read(IdentificationNumbers.ComparableKey(d.Number, d.Type)) : null;
}
