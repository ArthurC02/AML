using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization.Identifications;

namespace Aml.Core.IdentityAdjudication.LegalPersons;

internal sealed record EntityIdentifiers(ProfileKey ProfileKey, List<PartyIdentification> Subject, List<PartyIdentification> Profile)
{
    public List<(PartyIdentification Own, PartyIdentification Listed)> Comparable { get; } =
        Subject.SelectMany(a => Profile.Where(b => a.IsComparableWith(b, person: false)), (a, b) => (a, b)).ToList();

    public static EntityIdentifiers Of(CandidatePair pair) => new(pair.Profile.ProfileKey,
        new[] { pair.Subject.Identification, EntityDecision.TaxRegistration(pair.Subject) }.OfType<PartyIdentification>().Where(d => d.IdentificationType.IsEntity).ToList(),
        (pair.Profile.Identifications ?? []).Where(d => d.IdentificationType.IsEntity).ToList());

    public string? OtherNumberOfKind(PartyIdentification own)
    {
        var (type, key, country) = (own.IdentificationType, own.ComparableNumber(person: false), own.KeyCountry());
        bool Other(PartyIdentification d) => d.IdentificationType == type && d.KeyCountry() == country && d.ComparableNumber(person: false) is { } other && other != key;
        if (SideHolding(Other) is not { } side) return null;
        return type.IsImo ? EntityWords.OtherImoNumber(side) : EntityWords.OtherRegistrationNumber(side, country);
    }

    private string? SideHolding(Predicate<PartyIdentification> number)
    {
        if (Subject.Exists(number)) return EntityWords.SubjectSide;
        return Profile.Exists(number) ? EntityWords.ProfileSide(ProfileKey) : null;
    }

    public string? OtherKindDiffers(IdentificationType type) =>
        Comparable.Where(x => x.Own.IdentificationType != type && x.Own.ComparableNumber(person: false) != x.Listed.ComparableNumber(person: false))
            .Select(x => type.IsImo
                ? EntityWords.RegistrationDiffers(x.Own.ComparedCountry())
                : EntityWords.ImoDiffers)
            .FirstOrDefault();
}
