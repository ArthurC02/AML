using Aml.Core.Normalization;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

// The national-ID comparison NATIONAL_ID_CONFLICT and the suspect-ID downgrade read (the ID's own rules: TaiwanNationalId).
public static partial class HardConflictGate
{
    internal readonly record struct NationalIds(bool SharesNumber, bool Conflict, bool Suspect);

    internal static NationalIds CompareNationalIds(ScreenedSubject s, SourceProfile p)
    {
        if (s.IsEntity || !p.IsPersonRecord) return default;
        var own = s.Document is { } doc ? NationalId(doc) : null;
        var ids = ProfileNationalIds(p);
        var suspect = own is not null && ContradictsGender(own.Value, s.Gender)
            || ids.Exists(id => id is not null && ContradictsGender(id.Value, p.Gender))
            || ids.Where(id => id is not null).Distinct().Skip(1).Any();
        if (own is null) return new(false, false, suspect);
        var customer = own.Value;
        var shares = ProfileContainsNumber(p, customer.Key);
        var conflict = !shares && ids.Count > 0 && ids.TrueForAll(id => id is not null && customer.IsMateriallyDifferent(id.Value));
        return new(shares, conflict, suspect);
    }

    /// <summary>
    /// The contrast assumes one valid Taiwan ID at least three positions away, consistent with the Profile gender.
    /// A matching key elsewhere is checked by the caller.
    /// </summary>
    internal static bool NationalIdConflictWouldApply(ScreenedSubject s, SourceProfile p) =>
        !s.IsEntity && p.IsPersonRecord && s.Document is { } own && NationalId(own) is not null
        && !(p.Documents ?? []).Any(d => d.DocumentType.IsNationalId);

    private static List<TaiwanNationalId?> ProfileNationalIds(SourceProfile p) =>
        (p.Documents ?? []).Where(d => d.DocumentType.IsNationalId).Select(NationalId).ToList();

    // A hit on the loose identifier key only cancels the conflict; it never becomes document support.
    private static bool ProfileContainsNumber(SourceProfile p, string own) =>
        (p.Documents ?? []).Any(d => DocumentNumbers.Key(d.Number) == own)
        || (p.OtherIdentifiers ?? []).Any(id => DocumentNumbers.Key(id.Number) == own);

    // Only the two named contradictions: a stated value that is neither male nor female contradicts nothing.
    private static bool ContradictsGender(TaiwanNationalId id, Gender? stated) =>
        (id.Gender, stated) is (Gender.Male, Gender.Female) or (Gender.Female, Gender.Male);

    private static TaiwanNationalId? NationalId(Document d) =>
        d.DocumentType.IsNationalId && d.ComparedCountry() == TaiwanIdentity.NationalIdCountry ? TaiwanNationalId.Read(DocumentNumbers.ComparableKey(d.Number, d.Type)) : null;
}
