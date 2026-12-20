using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.Parameters;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Documents;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.IdentityAdjudication.LegalPersons;

/// <summary>
/// docs/domain/identity-rules.md#legal-persons-organisations-and-ships: a record that is not a Person record, decided by its
/// identifiers before the gate.
/// </summary>
internal static class EntityDecision
{
    /// <summary>docs/domain/identity-rules.md#direct-entity-identifier-match (user, 2026-12-08); nothing here is automatic NO_MATCH.</summary>
    internal static IdentityResult Decide(CandidatePair pair, Dictionary<EvidenceGroup, Evidence> e)
    {
        const EvidenceGroup g = EvidenceGroup.EntityIdentifier;
        var (s, p) = (pair.Subject, pair.Profile);
        if (!s.IsEntity) return new IdentityResult(e, null, null, IdentityDecision.Review, [ReasonCodes.NonPersonSubjectReview]);
        var subject = SubjectEntityIdentifiers(s);
        var profile = (p.Documents ?? []).Where(d => d.DocumentType.IsEntity).ToList();
        var comparable = subject.SelectMany(a => profile.Where(b => EvidenceBuilder.AreComparable(a, b)), (a, b) => (a, b)).ToList();
        if (comparable.Count == 0) return NoComparableIdentifier(e, subject, profile);
        var equal = comparable.Where(x => x.a.ComparableNumber(person: false) == x.b.ComparableNumber(person: false)).ToList();
        if (equal.Count > 0) return EqualIdentifiers(pair, e, equal, comparable, subject, profile);
        e[g] = new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.EntityIdentifierConflict);
        return new IdentityResult(e, null, Stage3Rows.Conflict, IdentityDecision.Review, [ReasonCodes.EntityIdentifierConflict]);
    }

    private static IdentityResult NoComparableIdentifier(Dictionary<EvidenceGroup, Evidence> e, List<Document> subject, List<Document> profile)
    {
        const EvidenceGroup g = EvidenceGroup.EntityIdentifier;
        e[g] = new(g, Direction.Neutral, subject.Count == 0 ? ComparisonStatus.SubjectMissing : profile.Count == 0 ? ComparisonStatus.ProfileMissing : ComparisonStatus.Uncertain);
        // A senior manager of the same name on both sides is partial support: a person still decides, but sooner.
        if (e.GetValueOrDefault(EvidenceGroup.Relationship)?.Detail == EvidenceDetails.SameNamedSeniorManager)
            return new IdentityResult(e, null, Stage3Rows.PartialSupport, IdentityDecision.Review, [ReasonCodes.EntitySeniorManagerAgreement]);
        // A name alone concludes nothing (user: name-only agreement stays REVIEW until measured); differing names are no NO_MATCH.
        return e[EvidenceGroup.Name].OrganisationNames?.Names is { Agrees: true } names
            ? new IdentityResult(e, null, names.Level == OrganisationNameLevel.ShortStem ? null : Stage3Rows.PartialSupport, IdentityDecision.Review,
                [ReasonCodes.EntityNameAgreement])
            : new IdentityResult(e, null, null, IdentityDecision.Review, [ReasonCodes.NonPersonSubjectReview]);
    }

    private static IdentityResult EqualIdentifiers(CandidatePair pair, Dictionary<EvidenceGroup, Evidence> e, List<(Document a, Document b)> equal,
        List<(Document a, Document b)> comparable, List<Document> subject, List<Document> profile)
    {
        const EvidenceGroup g = EvidenceGroup.EntityIdentifier;
        var (s, p) = (pair.Subject, pair.Profile);
        var identifiers = equal.GroupBy(x => (Type: x.a.DocumentType, Key: x.a.ComparableNumber(person: false)!, Country: x.a.KeyCountry()))
            .Select(g => (g.Key.Type, g.Key.Key, g.Key.Country,
                Labelled: g.Any(x => DocumentNumbers.IsUniformNumberLabel(x.a.TypeAsWritten) && DocumentNumbers.IsUniformNumberLabel(x.b.TypeAsWritten)),
                Other: OtherNumberOfKind(g.Key.Type, g.Key.Key, g.Key.Country, subject, profile, p) ?? OtherKindDiffers(g.Key.Type, comparable))).ToList();
        // A record is never both a vessel and an organisation, so one kind decides; anything else is UNIQUE support on row 2.
        var deciding = identifiers.Where(i => i.Other is null && (i.Type.IsImo
            ? s.IsVessel && p.IsVesselRecord && RegistrationNumbers.IsValidImo(i.Key)
            : s.IsLegalPerson && p.IsOrganisationRecord && RegistrationNumbers.IsValid(i.Key, i.Country)
                && (i.Country != TaiwanIdentity.RegistrationCountry || i.Labelled))).Select(i => i.Type).ToList();
        if (deciding.Count == 0)
        {
            e[g] = new(g, Direction.Support, ComparisonStatus.Exact, Strength.Unique, Note: identifiers.Select(i => i.Other).FirstOrDefault(n => n is not null));
            return new IdentityResult(e, null, Stage3Rows.UniqueIdentifier, IdentityDecision.ProbableMatch, [ReasonCodes.EntityIdentifierAgreement]);
        }
        var imo = !deciding.Exists(t => t.IsRegistration);
        e[g] = new(g, Direction.Support, ComparisonStatus.Exact, Strength.Unique, imo ? EvidenceDetails.SameImoNumber : null,
            NamesDiffer(pair, e[EvidenceGroup.Name], imo ? "船舶 IMO 號碼" : "登記號碼"));
        return new IdentityResult(e, null, null, IdentityDecision.Match, [ReasonCodes.DirectEntityIdentifierMatch, ReasonCodes.EntityIdentifierAgreement]);
    }

    // A note beside the MATCH; it blocks nothing.
    private static string? NamesDiffer(CandidatePair pair, Evidence name, string identifier)
    {
        if (name.Status is not (ComparisonStatus.Partial or ComparisonStatus.Conflict) || name.Detail == EvidenceDetails.NotComparableCrossScript) return null;
        static string Named(IEnumerable<string> names) => string.Join("、", names.Where(n => OrganisationNames.Key(n) is not null).Select(n => $"「{n}」"));
        var (subject, profile) = (Named(pair.Subject.Names), Named(pair.Profile.Names));
        return subject.Length == 0 || profile.Length == 0 ? null
            : $"{identifier}相同，但名稱不完全相同：受檢對象{subject}；名單 {pair.Profile.ProfileKey}{profile}；依{identifier}判定為同一實體，請留意名稱差異（更名、譯名或分支機構）";
    }

    /// <summary>
    /// Another number of the kind on one side (identity-rules.md#direct-entity-identifier-match): the user's ruling for a list
    /// Profile's registration numbers (2026-12-08, 「保守」); the subject side and IMO numbers are the requester's, by analogy.
    /// </summary>
    private static string? OtherNumberOfKind(DocumentType type, string key, string? country, List<Document> subject, List<Document> profile, SourceProfile p)
    {
        bool Other(Document d) => d.DocumentType == type && d.KeyCountry() == country && d.ComparableNumber(person: false) is { } other && other != key;
        var side = subject.Exists(Other) ? "受檢對象" : profile.Exists(Other) ? $"名單 {p.ProfileKey}" : null;
        return side is null ? null
            : type.IsImo ? $"船舶 IMO 號碼相同，但{side}另載其他 IMO 號碼，可能不是同一艘船；未自動判定，請覆核"
            : $"登記號碼相同，但{side}另載同一登記處（{country}）的其他登記號碼，可能不是同一家公司；未自動判定，請覆核";
    }

    private static string? OtherKindDiffers(DocumentType type, List<(Document a, Document b)> comparable) =>
        comparable.Where(x => x.a.DocumentType != type && x.a.ComparableNumber(person: false) != x.b.ComparableNumber(person: false))
            .Select(x => type.IsImo
                ? $"船舶 IMO 號碼相同，但雙方同一登記處（{x.a.ComparedCountry()}）的登記號碼不同，可能不是同一實體；未自動判定，請覆核"
                : "登記號碼相同，但雙方的船舶 IMO 號碼不同，可能不是同一實體；未自動判定，請覆核")
            .FirstOrDefault();

    private static List<Document> SubjectEntityIdentifiers(ScreenedSubject s) =>
        new[] { s.Document, TaxRegistration(s) }.OfType<Document>().Where(d => d.DocumentType.IsEntity).ToList();

    /// <summary>No country where the nationality cannot be read, so a Hong Kong company's number is never read as a 統一編號.</summary>
    internal static Document? TaxRegistration(ScreenedSubject s)
    {
        if (s.TaxId is not { State: ValueState.Present, Value: { } tax }) return null;
        var countries = EvidenceBuilder.ComparedCountries(s.Nationalities);
        var unread = s.Nationalities.Any(n => SourceValues.NullIfPlaceholder(n) is not null && SourceValues.TypedCountries(n).Count == 0)
            || s.Findings.Any(f => NationalityUnread.Any(prefix => f.StartsWith(prefix, StringComparison.Ordinal)));
        var country = countries.Contains(TaiwanIdentity.RegistrationCountry) ? TaiwanIdentity.RegistrationCountry
            : unread ? null
            : countries.Count == 0 ? TaiwanIdentity.RegistrationCountry
            : countries.Count == 1 ? countries.First() : null;
        return new Document(DocumentType.RegistrationNumber, tax, country) { TypeAsWritten = TaxFieldLabel };
    }

    private const string TaxFieldLabel = "稅號/統一編號";

    // The findings on a nationality cell that holds something but no one country: a value not mapped to a single country, or placeholder text.
    private static readonly string[] NationalityUnread = [$"{Findings.Ambiguous}:國籍", "PLACEHOLDER_TEXT:國籍"];
}
