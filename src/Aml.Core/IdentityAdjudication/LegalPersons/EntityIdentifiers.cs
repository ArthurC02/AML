using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization.Documents;

namespace Aml.Core.IdentityAdjudication.LegalPersons;

internal sealed record EntityIdentifiers(ProfileKey ProfileKey, List<Document> Subject, List<Document> Profile)
{
    public List<(Document Own, Document Listed)> Comparable { get; } =
        Subject.SelectMany(a => Profile.Where(b => EvidenceBuilder.AreComparable(a, b)), (a, b) => (a, b)).ToList();

    public static EntityIdentifiers Of(CandidatePair pair) => new(pair.Profile.ProfileKey,
        new[] { pair.Subject.Document, EntityDecision.TaxRegistration(pair.Subject) }.OfType<Document>().Where(d => d.DocumentType.IsEntity).ToList(),
        (pair.Profile.Documents ?? []).Where(d => d.DocumentType.IsEntity).ToList());

    public string? OtherNumberOfKind(Document own)
    {
        var (type, key, country) = (own.DocumentType, own.ComparableNumber(person: false), own.KeyCountry());
        bool Other(Document d) => d.DocumentType == type && d.KeyCountry() == country && d.ComparableNumber(person: false) is { } other && other != key;
        var side = Subject.Exists(Other) ? EntityWords.SubjectSide : Profile.Exists(Other) ? EntityWords.ProfileSide(ProfileKey) : null;
        return side is null ? null
            : type.IsImo ? EntityWords.OtherImoNumber(side)
            : EntityWords.OtherRegistrationNumber(side, country);
    }

    public string? OtherKindDiffers(DocumentType type) =>
        Comparable.Where(x => x.Own.DocumentType != type && x.Own.ComparableNumber(person: false) != x.Listed.ComparableNumber(person: false))
            .Select(x => type.IsImo
                ? EntityWords.RegistrationDiffers(x.Own.ComparedCountry())
                : EntityWords.ImoDiffers)
            .FirstOrDefault();
}
