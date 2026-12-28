using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.IdentityAdjudication.LegalPersons;

internal sealed class EntityDecision
{
    private readonly ComparedPair pair;
    private readonly EntityIdentifiers identifiers;
    private readonly IReadOnlyList<EqualIdentifier> equal;

    internal EntityDecision(ComparedPair pair)
    {
        this.pair = pair;
        identifiers = EntityIdentifiers.Of(pair.Candidate);
        equal = identifiers.Equal();
    }

    internal IdentityResult Decide() =>
        AgainstANaturalPerson()
        ?? DirectIdentifierMatch()
        ?? AnotherEqualNumber()
        ?? DifferentNumber()
        ?? SameSeniorManager()
        ?? SameOrganisationName()
        ?? WithoutComparableIdentifier(ReasonCodes.NonPersonSubjectReview);

    private IdentityResult? AgainstANaturalPerson() =>
        pair.Subject.IsEntity ? null : IdentityResult.OnNonPersonRecord(pair.Evidence, ReasonCodes.NonPersonSubjectReview);

    private IdentityResult? DirectIdentifierMatch()
    {
        var deciding = equal.Where(i => i.Decides(pair.Subject, pair.Profile)).ToList();
        if (deciding.Count == 0) return null;
        var byRegistration = deciding.Exists(i => i.Type.IsRegistration);
        var namesDiffer = NamesDiffer(byRegistration ? EntityWords.RegistrationNumber : EntityWords.ImoNumber);
        return IdentityResult.MatchedDirectly(Showing(Agreement(namesDiffer) with { Detail = byRegistration ? null : EvidenceDetails.SameImoNumber }), IdentityBasis.DirectEntityIdentifier);
    }

    private IdentityResult? AnotherEqualNumber()
    {
        if (equal.Count == 0) return null;
        var contradiction = equal.Select(i => i.Contradiction).FirstOrDefault(c => c is not null);
        var probable = IdentityResult.OnNonPersonRecord(Showing(Agreement(contradiction)), ReasonCodes.EntityIdentifierAgreement, Stage3Rows.UniqueIdentifier);
        return contradiction is null ? probable.WithNothingAgainst() : probable;
    }

    private IdentityResult? DifferentNumber()
    {
        if (identifiers.Comparable.Count == 0) return null;
        var conflict = new Evidence(EvidenceGroup.EntityIdentifier, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.EntityIdentifierConflict);
        return IdentityResult.OnNonPersonRecord(Showing(conflict), ReasonCodes.EntityIdentifierConflict, Stage3Rows.Conflict);
    }

    private IdentityResult? SameSeniorManager() =>
        pair.Evidence.GetValueOrDefault(EvidenceGroup.Relationship)?.NamesTheSameSeniorManager() == true
            ? WithoutComparableIdentifier(ReasonCodes.EntitySeniorManagerAgreement, Stage3Rows.PartialSupport) : null;

    private IdentityResult? SameOrganisationName()
    {
        if (pair.Evidence.Name.OrganisationNames?.Names is not { Agrees: true } names) return null;
        return WithoutComparableIdentifier(ReasonCodes.EntityNameAgreement, names.Level == OrganisationNameLevel.ShortStem ? null : Stage3Rows.PartialSupport);
    }

    private IdentityResult WithoutComparableIdentifier(string reason, int? row = null) =>
        IdentityResult.OnNonPersonRecord(Showing(new(EvidenceGroup.EntityIdentifier, Direction.Neutral, identifiers.WhyNotComparable())), reason, row);

    private ComparedEvidence Showing(Evidence identifier) => pair.Evidence.With(identifier);

    private static Evidence Agreement(string? note) => new(EvidenceGroup.EntityIdentifier, Direction.Support, ComparisonStatus.Exact, Strength.Unique, Note: note);

    private string? NamesDiffer(string identifier)
    {
        var name = pair.Evidence.Name;
        if (name.Status is not (ComparisonStatus.Partial or ComparisonStatus.Conflict) || name.HasNoCommonScript()) return null;
        static string Named(IEnumerable<string> names) => EntityWords.Names(names.Where(n => OrganisationNames.Key(n) is not null));
        var (subject, profile) = (Named(pair.Subject.Names), Named(pair.Profile.Names));
        return subject.Length == 0 || profile.Length == 0 ? null
            : EntityWords.NamesDiffer(identifier, subject, EntityWords.ProfileSide(pair.Profile.ProfileKey) + profile);
    }
}
