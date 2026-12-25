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

    private static List<ComparisonRow> Comparison(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence> e, DateOnly? asOf)
    {
        ComparisonStatus StatusOf(EvidenceGroup g) => e.TryGetValue(g, out var v) ? v.Status : ComparisonStatus.SubjectMissing;
        string? DetailOf(EvidenceGroup g) => e.TryGetValue(g, out var v) ? v.Detail : null;
        var f = ComparisonWords.Fields;
        var subjectCountries = s.Addresses.Select(a => a.Country).OfType<string>().Distinct().ToList();
        var identifier = e.ContainsKey(EvidenceGroup.EntityIdentifier) ? EvidenceGroup.EntityIdentifier : EvidenceGroup.Document;
        var other = OtherGroups.Select(g => e.GetValueOrDefault(g)).OfType<Evidence>().ToList();
        var related = p.Relationships.Where(r => !r.IsEmployer()).ToList();
        var organisation = e.GetValueOrDefault(EvidenceGroup.Name)?.OrganisationNames;

        List<ComparisonRow> rows =
        [
            NameRow(f[0], s.Names.Where(CjkText.HasCjk), p.Names.Where(CjkText.HasCjk), organisation?.Cjk),
            NameRow(f[1], s.Names.Where(n => !CjkText.HasCjk(n)), p.Names.Where(n => !CjkText.HasCjk(n)), organisation?.Other),
            new(f[2], WithLocation(s.Nationalities, subjectCountries), WithLocation(p.Citizenship, p.AddressCountries), StatusOf(EvidenceGroup.Nationality), null,
                subjectCountries.Count == 0 || p.AddressCountries.Count == 0 ? null : subjectCountries.Intersect(p.AddressCountries).Any() ? ComparisonWords.SameLocationCountry : ComparisonWords.DifferentLocationCountry),
            new(f[3], s.DateOfBirth is { } own ? WithAge(own, asOf) : null, NullIfEmpty(Join(p.DatesOfBirth.Select(d => WithAge(d, asOf)))), StatusOf(EvidenceGroup.DateOfBirth),
                DobDifference(e), NullIfEmpty(string.Join(SummarySentences.PartSeparator, new[] { EvidenceGroup.DateOfBirth, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate }.Select(g => e.GetValueOrDefault(g)?.Note).OfType<string>()))),
            new(f[4], Gender(s.Gender), Gender(p.Gender), StatusOf(EvidenceGroup.Gender), DetailOf(EvidenceGroup.StatedGender), e.GetValueOrDefault(EvidenceGroup.StatedGender)?.Note),
            new(f[5], NullIfEmpty(Join(new[] { s.Document is { } d ? $"{d.Type} {CjkText.Mask(d.Number)}" : null,
                    s.IsEntity && s.TaxId is { State: ValueState.Present, Value: { } tax } ? ComparisonWords.TaxNumber(CjkText.Mask(tax)) : null }.OfType<string>())),
                NullIfEmpty(Join((p.Documents ?? []).Select(x => $"{x.Type} {CjkText.Mask(x.Number)}"))), StatusOf(identifier), DetailOf(identifier),
                identifier == EvidenceGroup.EntityIdentifier ? e[identifier].Note : null),
            new(f[6], NullIfEmpty(Join(SubjectAddresses(s))), NullIfEmpty(Join(ProfileAddresses(p))),
                StatusOf(EvidenceGroup.Address), DetailOf(EvidenceGroup.Address)),
            new(f[7], NullIfEmpty(Join(SubjectOccupations(s))), NullIfEmpty(Join(ProfileRoles(p))),
                StatusOf(EvidenceGroup.Employment), DetailOf(EvidenceGroup.Employment)),
            new(f[8], NullIfEmpty(Join(new[] { s.ReferenceNumber is { } r ? ComparisonWords.ReferenceNumber(CjkText.Mask(r)) : null }.OfType<string>().Concat((s.Relatives ?? []).Select(x => $"{x.Relation} {x.Name}")))),
                NullIfEmpty(Join((p.OtherIdentifiers ?? []).Select(x => $"{x.Label} {CjkText.Mask(x.Number)}").Concat(related.Take(RelatedShownInRow).Select(x => $"{x.Relation} {x.Name}"))
                    .Concat(related.Count > RelatedShownInRow ? [ComparisonWords.RelatedTotal(related.Count)] : []))),
                other.Count == 0 ? ComparisonStatus.SubjectMissing : other.Select(x => x.Status).MinBy(x => Array.IndexOf(MostTellingFirst, x)),
                NullIfEmpty(string.Join(SummarySentences.PartSeparator, new[] { s.ReferenceNumber is null ? null : EvidenceDetails.NotADocument }.Concat(other.Select(x => x.Detail)).OfType<string>().Distinct()))),
        ];
        return p.ProfileKey.IsDocumentFirm ? [.. rows.Take(2), .. rows.Skip(2).Select(r => r with { ProfileValue = null, Status = ComparisonStatus.ProfileMissing, Difference = null, Note = ComparisonWords.DocumentFirmFieldNotRead })]
            : rows;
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

    private static ComparisonRow NameRow(string field, IEnumerable<string> subject, IEnumerable<string> profile, OrganisationNameComparison? organisation)
    {
        var sv = subject.ToList();
        var pv = profile.ToList();
        var (status, detail) = organisation?.AsEvidence ?? NameComparison.CompareNames(sv, pv);
        return new(field, NullIfEmpty(Join(sv)), NullIfEmpty(Join(pv)), status, detail);
    }
}
