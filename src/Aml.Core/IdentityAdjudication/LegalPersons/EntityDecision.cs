using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.Parameters;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Documents;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.IdentityAdjudication.LegalPersons;

internal static class EntityDecision
{
    internal static IdentityResult Decide(CandidatePair pair, Dictionary<EvidenceGroup, Evidence> e)
    {
        if (!pair.Subject.IsEntity) return new IdentityResult(e, null, null, IdentityDecision.Review, [ReasonCodes.NonPersonSubjectReview]);
        var identifiers = EntityIdentifiers.Of(pair);
        if (identifiers.Comparable.Count == 0) return NoComparableIdentifier(e, identifiers);
        if (identifiers.Comparable.Exists(SameNumber)) return EqualIdentifiers(pair, e, identifiers);
        const EvidenceGroup g = EvidenceGroup.EntityIdentifier;
        e[g] = new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.EntityIdentifierConflict);
        return new IdentityResult(e, null, Stage3Rows.Conflict, IdentityDecision.Review, [ReasonCodes.EntityIdentifierConflict]);
    }

    private static bool SameNumber((Document Own, Document Listed) x) => x.Own.ComparableNumber(person: false) == x.Listed.ComparableNumber(person: false);

    private static IdentityResult NoComparableIdentifier(Dictionary<EvidenceGroup, Evidence> e, EntityIdentifiers identifiers)
    {
        const EvidenceGroup g = EvidenceGroup.EntityIdentifier;
        e[g] = new(g, Direction.Neutral, identifiers.Subject.Count == 0 ? ComparisonStatus.SubjectMissing
            : identifiers.Profile.Count == 0 ? ComparisonStatus.ProfileMissing : ComparisonStatus.Uncertain);
        if (e.GetValueOrDefault(EvidenceGroup.Relationship)?.Detail == EvidenceDetails.SameNamedSeniorManager)
            return new IdentityResult(e, null, Stage3Rows.PartialSupport, IdentityDecision.Review, [ReasonCodes.EntitySeniorManagerAgreement]);
        return e[EvidenceGroup.Name].OrganisationNames?.Names is { Agrees: true } names
            ? new IdentityResult(e, null, names.Level == OrganisationNameLevel.ShortStem ? null : Stage3Rows.PartialSupport, IdentityDecision.Review,
                [ReasonCodes.EntityNameAgreement])
            : new IdentityResult(e, null, null, IdentityDecision.Review, [ReasonCodes.NonPersonSubjectReview]);
    }

    private static IdentityResult EqualIdentifiers(CandidatePair pair, Dictionary<EvidenceGroup, Evidence> e, EntityIdentifiers identifiers)
    {
        const EvidenceGroup g = EvidenceGroup.EntityIdentifier;
        var (s, p) = (pair.Subject, pair.Profile);
        var equal = identifiers.Comparable.Where(SameNumber).GroupBy(x => (Type: x.Own.DocumentType, Key: x.Own.ComparableNumber(person: false)!, Country: x.Own.KeyCountry()))
            .Select(g => (g.Key.Type, g.Key.Key, g.Key.Country,
                Labelled: g.Any(x => DocumentNumbers.IsUniformNumberLabel(x.Own.TypeAsWritten) && DocumentNumbers.IsUniformNumberLabel(x.Listed.TypeAsWritten)),
                Other: identifiers.OtherNumberOfKind(g.First().Own) ?? identifiers.OtherKindDiffers(g.Key.Type))).ToList();
        var deciding = equal.Where(i => i.Other is null && (i.Type.IsImo
            ? s.IsVessel && p.IsVesselRecord && RegistrationNumbers.IsValidImo(i.Key)
            : s.IsLegalPerson && p.IsOrganisationRecord && RegistrationNumbers.IsValid(i.Key, i.Country)
                && (i.Country != TaiwanIdentity.RegistrationCountry || i.Labelled))).Select(i => i.Type).ToList();
        if (deciding.Count == 0)
        {
            e[g] = new(g, Direction.Support, ComparisonStatus.Exact, Strength.Unique, Note: equal.Select(i => i.Other).FirstOrDefault(n => n is not null));
            return new IdentityResult(e, null, Stage3Rows.UniqueIdentifier, IdentityDecision.ProbableMatch, [ReasonCodes.EntityIdentifierAgreement])
            { StrongWithoutConcludingRule = equal.TrueForAll(i => i.Other is null) };
        }
        var imo = !deciding.Exists(t => t.IsRegistration);
        e[g] = new(g, Direction.Support, ComparisonStatus.Exact, Strength.Unique, imo ? EvidenceDetails.SameImoNumber : null,
            NamesDiffer(pair, e[EvidenceGroup.Name], imo ? EntityWords.ImoNumber : EntityWords.RegistrationNumber));
        return new IdentityResult(e, null, null, IdentityDecision.Match, [ReasonCodes.DirectEntityIdentifierMatch, ReasonCodes.EntityIdentifierAgreement]);
    }

    private static string? NamesDiffer(CandidatePair pair, Evidence name, string identifier)
    {
        if (name.Status is not (ComparisonStatus.Partial or ComparisonStatus.Conflict) || name.Detail == EvidenceDetails.NotComparableCrossScript) return null;
        static string Named(IEnumerable<string> names) => EntityWords.Names(names.Where(n => OrganisationNames.Key(n) is not null));
        var (subject, profile) = (Named(pair.Subject.Names), Named(pair.Profile.Names));
        return subject.Length == 0 || profile.Length == 0 ? null
            : EntityWords.NamesDiffer(identifier, subject, EntityWords.ProfileSide(pair.Profile.ProfileKey) + profile);
    }

    internal static Document? TaxRegistration(ScreenedSubject s) => s.TaxId is { State: ValueState.Present, Value: { } tax }
        ? new Document(DocumentType.RegistrationNumber, tax, TaxJurisdiction(s)) { TypeAsWritten = TaxFieldLabel }
        : null;

    private static string? TaxJurisdiction(ScreenedSubject s)
    {
        var countries = EvidenceBuilder.ComparedCountries(s.Nationalities);
        var unread = !s.Nationalities.All(EvidenceBuilder.ReadAsCountries)
            || s.Findings.Any(f => NationalityUnread.Any(prefix => f.StartsWith(prefix, StringComparison.Ordinal)));
        return countries.Contains(TaiwanIdentity.RegistrationCountry) || countries.Count == 0 ? TaiwanIdentity.RegistrationCountry
            : unread ? null
            : countries.Count == 1 ? countries.First() : null;
    }

    private const string TaxFieldLabel = "稅號/統一編號";

    private static readonly string[] NationalityUnread = [$"{Findings.Ambiguous}:{FieldLabels.Nationality}", $"PLACEHOLDER_TEXT:{FieldLabels.Nationality}"];
}
