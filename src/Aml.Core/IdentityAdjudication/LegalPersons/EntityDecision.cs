using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Identifications;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.IdentityAdjudication.LegalPersons;

internal static class EntityDecision
{
    internal static IdentityResult Decide(CandidatePair pair, Dictionary<EvidenceGroup, Evidence> e)
    {
        if (!pair.Subject.IsEntity) return IdentityResult.OnNonPersonRecord(e, ReasonCodes.NonPersonSubjectReview);
        var identifiers = EntityIdentifiers.Of(pair);
        if (identifiers.Comparable.Count == 0) return NoComparableIdentifier(e, identifiers);
        if (identifiers.Comparable.Exists(SameNumber)) return EqualIdentifiers(pair, e, identifiers);
        const EvidenceGroup g = EvidenceGroup.EntityIdentifier;
        e[g] = new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.EntityIdentifierConflict);
        return IdentityResult.OnNonPersonRecord(e, ReasonCodes.EntityIdentifierConflict, Stage3Rows.Conflict);
    }

    private static bool SameNumber((PartyIdentification Own, PartyIdentification Listed) x) => x.Own.ComparableNumber(person: false) == x.Listed.ComparableNumber(person: false);

    private static IdentityResult NoComparableIdentifier(Dictionary<EvidenceGroup, Evidence> e, EntityIdentifiers identifiers)
    {
        const EvidenceGroup g = EvidenceGroup.EntityIdentifier;
        e[g] = new(g, Direction.Neutral, WhyNotComparable(identifiers));
        if (e.GetValueOrDefault(EvidenceGroup.Relationship)?.NamesTheSameSeniorManager() == true)
            return IdentityResult.OnNonPersonRecord(e, ReasonCodes.EntitySeniorManagerAgreement, Stage3Rows.PartialSupport);
        if (e[EvidenceGroup.Name].OrganisationNames?.Names is not { Agrees: true } names) return IdentityResult.OnNonPersonRecord(e, ReasonCodes.NonPersonSubjectReview);
        return IdentityResult.OnNonPersonRecord(e, ReasonCodes.EntityNameAgreement, names.Level == OrganisationNameLevel.ShortStem ? null : Stage3Rows.PartialSupport);
    }

    private static ComparisonStatus WhyNotComparable(EntityIdentifiers identifiers)
    {
        if (identifiers.Subject.Count == 0) return ComparisonStatus.SubjectMissing;
        return identifiers.Profile.Count == 0 ? ComparisonStatus.ProfileMissing : ComparisonStatus.Uncertain;
    }

    private static IdentityResult EqualIdentifiers(CandidatePair pair, Dictionary<EvidenceGroup, Evidence> e, EntityIdentifiers identifiers)
    {
        const EvidenceGroup g = EvidenceGroup.EntityIdentifier;
        var (s, p) = (pair.Subject, pair.Profile);
        var equal = identifiers.Comparable.Where(SameNumber).GroupBy(x => (Type: x.Own.IdentificationType, Key: x.Own.ComparableNumber(person: false)!, Country: x.Own.KeyCountry()))
            .Select(g => (g.Key.Type, g.Key.Key, g.Key.Country,
                Labelled: g.Any(x => IdentificationNumbers.IsUniformNumberLabel(x.Own.TypeAsWritten) && IdentificationNumbers.IsUniformNumberLabel(x.Listed.TypeAsWritten)),
                Other: identifiers.OtherNumberOfKind(g.First().Own) ?? identifiers.OtherKindDiffers(g.Key.Type))).ToList();
        var deciding = equal.Where(i => i.Other is null && (i.Type.IsImo
            ? s.IsVessel && p.IsVesselRecord && RegistrationNumbers.IsValidImo(i.Key)
            : s.IsLegalPerson && p.IsOrganisationRecord && RegistrationNumbers.IsValid(i.Key, i.Country)
                && (i.Country != CountryCode.Taiwan || i.Labelled))).Select(i => i.Type).ToList();
        if (deciding.Count == 0)
        {
            e[g] = new(g, Direction.Support, ComparisonStatus.Exact, Strength.Unique, Note: equal.Select(i => i.Other).FirstOrDefault(n => n is not null));
            var probable = IdentityResult.OnNonPersonRecord(e, ReasonCodes.EntityIdentifierAgreement, Stage3Rows.UniqueIdentifier);
            return equal.TrueForAll(i => i.Other is null) ? probable.WithNothingAgainst() : probable;
        }
        var imo = !deciding.Exists(t => t.IsRegistration);
        e[g] = new(g, Direction.Support, ComparisonStatus.Exact, Strength.Unique, imo ? EvidenceDetails.SameImoNumber : null,
            NamesDiffer(pair, e[EvidenceGroup.Name], imo ? EntityWords.ImoNumber : EntityWords.RegistrationNumber));
        return IdentityResult.MatchedDirectly(e, IdentityBasis.DirectEntityIdentifier);
    }

    private static string? NamesDiffer(CandidatePair pair, Evidence name, string identifier)
    {
        if (name.Status is not (ComparisonStatus.Partial or ComparisonStatus.Conflict) || name.HasNoCommonScript()) return null;
        static string Named(IEnumerable<string> names) => EntityWords.Names(names.Where(n => OrganisationNames.Key(n) is not null));
        var (subject, profile) = (Named(pair.Subject.Names), Named(pair.Profile.Names));
        return subject.Length == 0 || profile.Length == 0 ? null
            : EntityWords.NamesDiffer(identifier, subject, EntityWords.ProfileSide(pair.Profile.ProfileKey) + profile);
    }

    internal static PartyIdentification? TaxRegistration(ScreenedSubject s) => s.TaxId is { State: ValueState.Present, Value: { } tax }
        ? new PartyIdentification(IdentificationType.RegistrationNumber, tax, TaxJurisdiction(s)?.Alpha2) { TypeAsWritten = TaxFieldLabel }
        : null;

    private static CountryCode? TaxJurisdiction(ScreenedSubject s)
    {
        var countries = EvidenceBuilder.ComparedCountries(s.Nationalities);
        var unread = !s.Nationalities.All(EvidenceBuilder.ReadAsCountries)
            || s.Findings.Any(f => f.IsAmbiguous(FieldLabels.Nationality) || f.IsPlaceholder(FieldLabels.Nationality));
        if (countries.Contains(CountryCode.Taiwan) || countries.Count == 0) return CountryCode.Taiwan;
        return !unread && countries.Count == 1 ? countries.First() : null;
    }

    private const string TaxFieldLabel = "稅號/統一編號";
}
