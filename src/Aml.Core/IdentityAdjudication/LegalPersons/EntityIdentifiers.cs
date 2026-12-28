using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Identifications;

namespace Aml.Core.IdentityAdjudication.LegalPersons;

internal sealed record EqualIdentifier(PartyIdentification Identification, bool LabelledUniformNumber, string? Contradiction)
{
    internal IdentificationType Type => Identification.IdentificationType;

    internal bool Decides(ScreenedSubject subject, SourceProfile profile)
    {
        var number = Identification.ComparableNumber(person: false)!;
        if (Contradiction is not null) return false;
        if (Type.IsImo) return subject.IsVessel && profile.IsVesselRecord && RegistrationNumbers.IsValidImo(number);
        var country = Identification.KeyCountry();
        return subject.IsLegalPerson && profile.IsOrganisationRecord && RegistrationNumbers.IsValid(number, country)
            && (country != CountryCode.Taiwan || LabelledUniformNumber);
    }
}

internal sealed record EntityIdentifiers(ProfileKey ProfileKey, List<PartyIdentification> Subject, List<PartyIdentification> Profile)
{
    internal List<(PartyIdentification Own, PartyIdentification Listed)> Comparable { get; } =
        Subject.SelectMany(a => Profile.Where(b => a.IsComparableWith(b, person: false)), (a, b) => (a, b)).ToList();

    internal static EntityIdentifiers Of(CandidatePair pair) => new(pair.Profile.ProfileKey,
        pair.Subject.AllIdentifications().Where(d => d.IdentificationType.IsEntity).ToList(),
        (pair.Profile.Identifications ?? []).Where(d => d.IdentificationType.IsEntity).ToList());

    internal IReadOnlyList<EqualIdentifier> Equal() =>
        [.. Comparable.Where(SameNumber).GroupBy(x => x.Own.IdentificationKey()).Select(g => (g.First().Own, Labelled: g.Any(BothLabelledUniformNumber)))
            .Select(x => new EqualIdentifier(x.Own, x.Labelled, OtherNumberOfKind(x.Own) ?? OtherKindDiffers(x.Own.IdentificationType)))];

    internal ComparisonStatus WhyNotComparable()
    {
        if (Subject.Count == 0) return ComparisonStatus.SubjectMissing;
        return Profile.Count == 0 ? ComparisonStatus.ProfileMissing : ComparisonStatus.Uncertain;
    }

    private static bool SameNumber((PartyIdentification Own, PartyIdentification Listed) x) => x.Own.IdentificationKey() == x.Listed.IdentificationKey();

    private static bool BothLabelledUniformNumber((PartyIdentification Own, PartyIdentification Listed) x) =>
        IdentificationNumbers.IsUniformNumberLabel(x.Own.TypeAsWritten) && IdentificationNumbers.IsUniformNumberLabel(x.Listed.TypeAsWritten);

    private string? OtherNumberOfKind(PartyIdentification own)
    {
        var (type, key, country) = (own.IdentificationType, own.IdentificationKey(), own.KeyCountry());
        bool Other(PartyIdentification d) => d.IdentificationType == type && d.KeyCountry() == country && d.IdentificationKey() is { } other && other != key;
        if (SideHolding(Other) is not { } side) return null;
        return type.IsImo ? EntityWords.OtherImoNumber(side) : EntityWords.OtherRegistrationNumber(side, country);
    }

    private string? SideHolding(Predicate<PartyIdentification> number)
    {
        if (Subject.Exists(number)) return EntityWords.SubjectSide;
        return Profile.Exists(number) ? EntityWords.ProfileSide(ProfileKey) : null;
    }

    private string? OtherKindDiffers(IdentificationType type) =>
        Comparable.Where(x => x.Own.IdentificationType != type && !SameNumber(x))
            .Select(x => type.IsImo ? EntityWords.RegistrationDiffers(x.Own.ComparedCountry()) : EntityWords.ImoDiffers)
            .FirstOrDefault();
}
