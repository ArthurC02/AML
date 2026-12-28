using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.Cases.Explanation;

public static partial class ExplanationBuilder
{
    private const int RelatedShownInRow = 5;

    private static List<ComparisonRow> Comparison(RealDates.Pair real, IReadOnlyDictionary<EvidenceGroup, Evidence> e, DateOnly? asOf)
    {
        var (s, p) = (real.Subject, real.Profile);
        var f = ComparisonWords.Fields;
        List<ComparisonRow> rows =
        [
            .. NameRows(s, p, e.GetValueOrDefault(EvidenceGroup.Name)?.OrganisationNames),
            CountryRow(s, p, StatusOf(e, EvidenceGroup.Nationality)),
            new(f[3], s.DateOfBirth is { } own ? WithAge(own, asOf) : null, NullIfEmpty(Join(p.DatesOfBirth.Select(d => WithAge(d, asOf)))), StatusOf(e, EvidenceGroup.DateOfBirth), DobDifference(e), DobNote(e)),
            new(f[4], Gender(s.Gender), Gender(p.Gender), StatusOf(e, EvidenceGroup.Gender), DetailOf(e, EvidenceGroup.StatedGender), e.GetValueOrDefault(EvidenceGroup.StatedGender)?.Note),
            IdentifierRow(s, p, e),
            new(f[6], NullIfEmpty(Join(SubjectAddresses(s))), NullIfEmpty(Join(ProfileAddresses(p))), StatusOf(e, EvidenceGroup.Address), DetailOf(e, EvidenceGroup.Address)),
            new(f[7], NullIfEmpty(Join(SubjectOccupations(s))), NullIfEmpty(Join(ProfileRoles(p))), StatusOf(e, EvidenceGroup.Employment), DetailOf(e, EvidenceGroup.Employment)),
            OtherRow(s, p, e),
        ];
        return p.ProfileKey.IsDocumentFirm ? [.. rows.Take(2), .. rows.Skip(2).Select(r => r with { ProfileValue = null, Status = ComparisonStatus.ProfileMissing, Difference = null, Note = ComparisonWords.DocumentFirmFieldNotRead })]
            : rows;
    }

    private static ComparisonStatus StatusOf(IReadOnlyDictionary<EvidenceGroup, Evidence> e, EvidenceGroup g) => e.GetValueOrDefault(g)?.Status ?? ComparisonStatus.SubjectMissing;

    private static string? DetailOf(IReadOnlyDictionary<EvidenceGroup, Evidence> e, EvidenceGroup g) => e.GetValueOrDefault(g)?.Detail;

    private static ComparisonRow CountryRow(ScreenedSubject s, SourceProfile p, ComparisonStatus nationality)
    {
        var located = s.Addresses.Select(a => a.Country).OfType<string>().Distinct().ToList();
        return new(ComparisonWords.Fields[2], WithLocation(s.Nationalities, located), WithLocation(p.Citizenship, p.AddressCountries), nationality, null,
            LocationNote(located, p.AddressCountries));
    }

    private static string? LocationNote(List<string> subject, IReadOnlyList<string> profile)
    {
        if (subject.Count == 0 || profile.Count == 0) return null;
        return subject.Intersect(profile).Any() ? ComparisonWords.SameLocationCountry : ComparisonWords.DifferentLocationCountry;
    }

    private static ComparisonRow IdentifierRow(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence> e)
    {
        var entity = e.GetValueOrDefault(EvidenceGroup.EntityIdentifier);
        var compared = entity is null ? EvidenceGroup.Document : EvidenceGroup.EntityIdentifier;
        var document = s.Identification is { } d ? $"{d.Type} {CjkText.Mask(d.Number)}" : null;
        var taxNumber = s.IsEntity && s.TaxId is { State: ValueState.Present, Value: { } tax } ? ComparisonWords.TaxNumber(CjkText.Mask(tax)) : null;
        return new(ComparisonWords.Fields[5], NullIfEmpty(Join(new[] { document, taxNumber }.OfType<string>())),
            NullIfEmpty(Join((p.Identifications ?? []).Select(x => $"{x.Type} {CjkText.Mask(x.Number)}"))), StatusOf(e, compared), DetailOf(e, compared), entity?.Note);
    }

    private static ComparisonRow OtherRow(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence> e)
    {
        var other = OtherGroups.Select(g => e.GetValueOrDefault(g)).OfType<Evidence>().ToList();
        var related = p.Relationships.Where(r => !r.IsEmployer()).ToList();
        IEnumerable<string> ofSubject = [.. s.ReferenceNumber is { } r ? [ComparisonWords.ReferenceNumber(CjkText.Mask(r))] : (string[])[], .. (s.Relatives ?? []).Select(x => $"{x.Relation} {x.Name}")];
        IEnumerable<string> ofProfile = [.. (p.OtherIdentifiers ?? []).Select(x => $"{x.Label} {CjkText.Mask(x.Number)}"), .. related.Take(RelatedShownInRow).Select(x => $"{x.Relation} {x.Name}"),
            .. related.Count > RelatedShownInRow ? [ComparisonWords.RelatedTotal(related.Count)] : (string[])[]];
        return new(ComparisonWords.Fields[8], NullIfEmpty(Join(ofSubject)), NullIfEmpty(Join(ofProfile)),
            other.Count == 0 ? ComparisonStatus.SubjectMissing : other.Select(x => x.Status).MinBy(x => Array.IndexOf(MostTellingFirst, x)),
            NullIfEmpty(string.Join(SummarySentences.PartSeparator, new[] { s.ReferenceNumber is null ? null : EvidenceDetails.NotADocument }.Concat(other.Select(x => x.Detail)).OfType<string>().Distinct())));
    }

    private static readonly EvidenceGroup[] OtherGroups = [EvidenceGroup.OtherIdentifier, EvidenceGroup.Relationship, EvidenceGroup.CompanyAssociation];

    private static readonly ComparisonStatus[] MostTellingFirst =
        [ComparisonStatus.Exact, ComparisonStatus.Partial, ComparisonStatus.Conflict, ComparisonStatus.Uncertain, ComparisonStatus.ProfileMissing, ComparisonStatus.SubjectMissing];

    private static string? WithLocation(IReadOnlyList<string> nationalities, IReadOnlyList<string> located) =>
        NullIfEmpty(string.Join(SummarySentences.PartSeparator, new[] { Join(nationalities), located.Count == 0 ? "" : ComparisonWords.Located(Join(located)) }.Where(x => x.Length > 0)));

    private static string WithAge(PartialDate dob, DateOnly? asOf)
    {
        if (asOf is not { } day) return dob.ToString();
        var at = new PartialDate(day.Year, day.Month, day.Day);
        var (min, max) = (dob.MinAgeAt(at), dob.MaxAgeAt(at));
        return min < 0 ? dob.ToString() : ComparisonWords.WithAge(dob, min, max);
    }

    private static IEnumerable<string> SubjectAddresses(ScreenedSubject s) =>
        s.Addresses.Select(a => a.State == ValueState.Present ? a.Normalized ?? a.Raw : SummarySentences.Noted(a.Raw, a.Detail));

    private static IEnumerable<string> ProfileAddresses(SourceProfile p)
    {
        if (p.AddressLines is not { Count: > 0 } lines) return p.AddressCountries;
        var oneCountryPerLine = lines.Count == p.AddressCountries.Count;
        return oneCountryPerLine ? lines.Zip(p.AddressCountries, (l, c) => SummarySentences.Noted(l, c)) : lines;
    }

    private static IEnumerable<string> SubjectOccupations(ScreenedSubject s) =>
        new[] { s.Occupation, s.Title is { } t ? ComparisonWords.Title(t) : null }.OfType<string>()
            .Concat((s.Employments ?? []).Select(x => ComparisonWords.Position(x.Title, x.Organization, x.From)));

    private static IEnumerable<string> ProfileRoles(SourceProfile p) =>
        p.Roles.Select(r => ComparisonWords.Position(r.Title, r.Organization, r.From))
            .Concat(p.Relationships.Where(r => r.IsEmployer()).Select(r => ComparisonWords.EmployedBy(r.Name)));

    private static string? DobDifference(IReadOnlyDictionary<EvidenceGroup, Evidence> e)
    {
        var parts = new List<string>();
        if (e.TryGetValue(EvidenceGroup.DateOfBirth, out var dob) && dob.Detail is not null) parts.Add(dob.Detail);
        if (e.TryGetValue(EvidenceGroup.StatedAge, out var age) && age.Detail is not null) parts.Add(age.Detail);
        if (e.TryGetValue(EvidenceGroup.StatedBirthDate, out var stated) && stated.Detail is not null) parts.Add(stated.Detail);
        return parts.Count == 0 ? null : string.Join(SummarySentences.PartSeparator, parts);
    }

    private static string? DobNote(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        NullIfEmpty(string.Join(SummarySentences.PartSeparator, new[] { EvidenceGroup.DateOfBirth, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate }.Select(g => e.GetValueOrDefault(g)?.Note).OfType<string>()));

    private static ComparisonRow[] NameRows(ScreenedSubject s, SourceProfile p, OrganisationNameEvidence? organisation)
    {
        var (subject, profile) = (s.Names.ToLookup(CjkText.HasCjk), p.Names.ToLookup(CjkText.HasCjk));
        return
        [
            NameRow([.. subject[true]], [.. profile[true]], organisation?.Cjk) with { Field = ComparisonWords.Fields[0] },
            NameRow([.. subject[false]], [.. profile[false]], organisation?.Other) with { Field = ComparisonWords.Fields[1] },
        ];
    }

    private static ComparisonRow NameRow(List<string> subject, List<string> profile, OrganisationNameComparison? organisation)
    {
        var (status, detail) = organisation?.AsEvidence ?? NameComparison.CompareNames(subject, profile);
        return new("", NullIfEmpty(Join(subject)), NullIfEmpty(Join(profile)), status, detail);
    }
}
