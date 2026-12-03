using Aml.Core.Normalization;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

// The national-ID comparison NATIONAL_ID_CONFLICT and the suspect-ID downgrade read (Taiwan's values: TaiwanIdentity).
public static partial class HardConflictGate
{
    internal readonly record struct NationalIds(bool SharesNumber, bool Conflict, bool Suspect);

    internal static NationalIds CompareNationalIds(ScreenedSubject s, SourceProfile p)
    {
        if (s.IsEntity || !IdentityDecisionPolicy.IsPersonRecord(p)) return default;
        var own = s.Document is { } doc ? NationalIdKey(doc) : null;
        var keys = ProfileNationalIdKeys(p);
        var suspect = own is not null && ContradictsGender(own, s.Gender)
            || keys.Exists(key => key is not null && ContradictsGender(key, p.Gender))
            || keys.OfType<string>().Distinct().Skip(1).Any();
        if (own is null) return new(false, false, suspect);
        var shares = ProfileContainsNumber(p, own);
        var conflict = !shares && keys.Count > 0 && keys.TrueForAll(key => key is not null && FarApart(own, key));
        return new(shares, conflict, suspect);
    }

    /// <summary>
    /// The contrast assumes one valid Taiwan ID at least three positions away, consistent with the Profile gender.
    /// A matching key elsewhere is checked by the caller.
    /// </summary>
    internal static bool NationalIdConflictWouldApply(ScreenedSubject s, SourceProfile p) =>
        !s.IsEntity && IdentityDecisionPolicy.IsPersonRecord(p) && s.Document is { } own && NationalIdKey(own) is not null
        && !(p.Documents ?? []).Any(IsNationalIdType);

    private static List<string?> ProfileNationalIdKeys(SourceProfile p) =>
        (p.Documents ?? []).Where(IsNationalIdType).Select(NationalIdKey).ToList();

    // A hit on the loose identifier key only cancels the conflict; it never becomes document support.
    private static bool ProfileContainsNumber(SourceProfile p, string own) =>
        (p.Documents ?? []).Any(d => DocumentNumbers.Key(d.Number) == own)
        || (p.OtherIdentifiers ?? []).Any(id => DocumentNumbers.Key(id.Number) == own);

    private static bool ContradictsGender(string key, Gender? gender) =>
        (key[1], gender) is (TaiwanIdentity.MaleIdDigit, Gender.Female) or (TaiwanIdentity.FemaleIdDigit, Gender.Male);

    private static bool FarApart(string own, string other) =>
        own.Zip(other, (a, b) => a != b).Count(different => different) >= TaiwanIdentity.MinimumDifferentIdCharacters;

    private static bool IsNationalIdType(Document d) => DocumentNumbers.TypeKey(d.Type) == DocumentNumbers.NationalIdType;

    private static string? NationalIdKey(Document d) =>
        IsNationalIdType(d) && d.ComparedCountry() == TaiwanIdentity.NationalIdCountry ? DocumentNumbers.ComparableKey(d.Number, d.Type) : null;
}
