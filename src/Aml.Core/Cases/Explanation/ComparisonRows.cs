using System.Globalization;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.NameForms;
using static Aml.Core.Cases.Explanation.SummarySentences;

namespace Aml.Core.Cases.Explanation;

internal static class ComparisonRows
{
    private const int RelatedShownInRow = 5;

    public static IReadOnlyList<ComparisonRow> Of(ScreenedPair kept, IReadOnlyDictionary<EvidenceGroup, Evidence> evidence)
    {
        var (subject, profile, _, asOf) = kept;
        List<ComparisonRow> rows =
        [
            .. NameRows(subject, profile, evidence.GetValueOrDefault(EvidenceGroup.Name)?.OrganisationNames),
            CountryRow(subject, profile, StatusOf(evidence, EvidenceGroup.Nationality)),
            new(ComparisonWords.Age, subject.DateOfBirth is { } own ? WithAge(own, asOf) : null, NullIfEmpty(Join(profile.DatesOfBirth.Select(d => WithAge(d, asOf)))),
                StatusOf(evidence, EvidenceGroup.DateOfBirth), OfBirthGroups(evidence, e => e.Detail), OfBirthGroups(evidence, e => e.Note)),
            new(ComparisonWords.Gender, GenderName(subject.Gender), GenderName(profile.Gender), StatusOf(evidence, EvidenceGroup.Gender), DetailOf(evidence, EvidenceGroup.StatedGender), evidence.GetValueOrDefault(EvidenceGroup.StatedGender)?.Note),
            IdentifierRow(subject, profile, evidence),
            new(ComparisonWords.Address, NullIfEmpty(Join(SubjectAddresses(subject))), NullIfEmpty(Join(ProfileAddresses(profile))), StatusOf(evidence, EvidenceGroup.Address), DetailOf(evidence, EvidenceGroup.Address)),
            new(ComparisonWords.Occupation, NullIfEmpty(Join(SubjectOccupations(subject))), NullIfEmpty(Join(ProfileRoles(profile))), StatusOf(evidence, EvidenceGroup.Employment), DetailOf(evidence, EvidenceGroup.Employment)),
            OtherRow(subject, profile, evidence),
        ];
        return profile.ProfileKey.IsDocumentFirm ? [.. rows.Take(2), .. rows.Skip(2).Select(r => r with { ProfileValue = null, Status = ComparisonStatus.ProfileMissing, Difference = null, Note = ComparisonWords.DocumentFirmFieldNotRead })]
            : rows;
    }

    private static ComparisonStatus StatusOf(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, EvidenceGroup group) => evidence.GetValueOrDefault(group)?.Status ?? ComparisonStatus.SubjectMissing;

    private static string? DetailOf(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, EvidenceGroup group) => evidence.GetValueOrDefault(group)?.Detail;

    private static ComparisonRow CountryRow(ScreenedSubject subject, SourceProfile profile, ComparisonStatus nationality)
    {
        var located = subject.Addresses.Select(a => a.Country).OfType<string>().Distinct().ToList();
        var row = new ComparisonRow(ComparisonWords.Country, WithLocation(subject.Nationalities, located), WithLocation(profile.Citizenship, profile.AddressCountries), nationality, null);
        if (located.Count == 0 || profile.AddressCountries.Count == 0) return row;
        return row with { Note = located.Intersect(profile.AddressCountries).Any() ? ComparisonWords.SameLocationCountry : ComparisonWords.DifferentLocationCountry };
    }

    private static ComparisonRow IdentifierRow(ScreenedSubject subject, SourceProfile profile, IReadOnlyDictionary<EvidenceGroup, Evidence> evidence)
    {
        var entity = evidence.GetValueOrDefault(EvidenceGroup.EntityIdentifier);
        var compared = entity is null ? EvidenceGroup.Document : EvidenceGroup.EntityIdentifier;
        var document = subject.Identification is { } d ? $"{d.Type} {CjkText.Mask(d.Number)}" : null;
        var taxNumber = subject.IsEntity && subject.TaxId is { } tax ? $"{ComparisonWords.TaxNumber} {CjkText.Mask(tax)}" : null;
        return new(ComparisonWords.Identifier, NullIfEmpty(Join(new[] { document, taxNumber }.OfType<string>())),
            NullIfEmpty(Join((profile.Identifications ?? []).Select(x => $"{x.Type} {CjkText.Mask(x.Number)}"))), StatusOf(evidence, compared), DetailOf(evidence, compared), entity?.Note);
    }

    private static ComparisonRow OtherRow(ScreenedSubject subject, SourceProfile profile, IReadOnlyDictionary<EvidenceGroup, Evidence> evidence)
    {
        var other = OtherGroups.Select(g => evidence.GetValueOrDefault(g)).OfType<Evidence>().ToList();
        var related = profile.Relationships.Where(r => !r.IsEmployer()).ToList();
        IEnumerable<string> ofSubject = [.. subject.ReferenceNumber is { } r ? [$"{ComparisonWords.ReferenceNumber} {CjkText.Mask(r)}"] : (string[])[], .. (subject.Relatives ?? []).Select(x => $"{x.Relation} {x.Name}")];
        IEnumerable<string> ofProfile = [.. (profile.OtherIdentifiers ?? []).Select(x => $"{x.Label} {CjkText.Mask(x.Number)}"), .. related.Take(RelatedShownInRow).Select(x => $"{x.Relation} {x.Name}"),
            .. related.Count > RelatedShownInRow ? [string.Format(CultureInfo.InvariantCulture, ComparisonWords.RelatedTotal, related.Count)] : (string[])[]];
        return new(ComparisonWords.Other, NullIfEmpty(Join(ofSubject)), NullIfEmpty(Join(ofProfile)),
            other.Count == 0 ? ComparisonStatus.SubjectMissing : other.Select(x => x.Status).MinBy(x => Array.IndexOf(MostTellingFirst, x)),
            NullIfEmpty(JoinParts(new[] { subject.ReferenceNumber is null ? null : EvidenceDetails.NotADocument }.Concat(other.Select(x => x.Detail)).OfType<string>().Distinct())));
    }

    private static readonly EvidenceGroup[] OtherGroups = [EvidenceGroup.OtherIdentifier, EvidenceGroup.Relationship, EvidenceGroup.CompanyAssociation];

    private static readonly ComparisonStatus[] MostTellingFirst =
        [ComparisonStatus.Exact, ComparisonStatus.Partial, ComparisonStatus.Conflict, ComparisonStatus.Uncertain, ComparisonStatus.ProfileMissing, ComparisonStatus.SubjectMissing];

    private static string? WithLocation(IReadOnlyList<string> nationalities, IReadOnlyList<string> located) =>
        NullIfEmpty(JoinParts(new[] { Join(nationalities), located.Count == 0 ? "" : ComparisonWords.Located(Join(located)) }.Where(x => x.Length > 0)));

    private static string WithAge(PartialDate dob, DateOnly? asOf)
    {
        if (asOf is not { } day) return dob.ToString();
        var at = new PartialDate(day.Year, day.Month, day.Day);
        var (min, max) = (dob.MinAgeAt(at), dob.MaxAgeAt(at));
        return min < 0 ? dob.ToString() : ComparisonWords.WithAge(dob, min, max);
    }

    private static IEnumerable<string> SubjectAddresses(ScreenedSubject subject) =>
        subject.Addresses.Select(a => a.IsPostalCodeOnly ? Noted(a.Raw, a.Detail) : a.Normalized ?? a.Raw);

    private static IEnumerable<string> ProfileAddresses(SourceProfile profile)
    {
        if (profile.AddressLines is not { Count: > 0 } lines) return profile.AddressCountries;
        var oneCountryPerLine = lines.Count == profile.AddressCountries.Count;
        return oneCountryPerLine ? lines.Zip(profile.AddressCountries, (l, c) => Noted(l, c)) : lines;
    }

    private static IEnumerable<string> SubjectOccupations(ScreenedSubject subject) =>
        new[] { subject.Occupation, subject.Title is { } t ? $"{ComparisonWords.Title} {t}" : null }.OfType<string>()
            .Concat((subject.Employments ?? []).Select(x => ComparisonWords.Position(x.Title, x.Organization, x.From)));

    private static IEnumerable<string> ProfileRoles(SourceProfile profile) =>
        profile.Roles.Select(r => ComparisonWords.Position(r.Title, r.Organization, r.From))
            .Concat(profile.Relationships.Where(r => r.IsEmployer()).Select(r => $"{ComparisonWords.EmployedBy} {r.Name}"));

    private static readonly EvidenceGroup[] BirthGroups = [EvidenceGroup.DateOfBirth, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate];

    private static string? OfBirthGroups(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, Func<Evidence, string?> part) =>
        NullIfEmpty(JoinParts(BirthGroups.Select(g => evidence.GetValueOrDefault(g)).OfType<Evidence>().Select(part).OfType<string>()));

    private static ComparisonRow[] NameRows(ScreenedSubject subject, SourceProfile profile, OrganisationNameEvidence? organisation)
    {
        var (subjectNames, profileNames) = (subject.Names.ToLookup(CjkText.HasCjk), profile.Names.ToLookup(CjkText.HasCjk));
        return
        [
            NameRow([.. subjectNames[true]], [.. profileNames[true]], organisation?.Cjk) with { Field = ComparisonWords.ChineseName },
            NameRow([.. subjectNames[false]], [.. profileNames[false]], organisation?.Other) with { Field = ComparisonWords.EnglishName },
        ];
    }

    private static ComparisonRow NameRow(List<string> subject, List<string> profile, OrganisationNameComparison? organisation)
    {
        var (status, detail) = organisation?.AsEvidence ?? NameComparison.CompareNames(subject, profile);
        return new("", NullIfEmpty(Join(subject)), NullIfEmpty(Join(profile)), status, detail);
    }
}
