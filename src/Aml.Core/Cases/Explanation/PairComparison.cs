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

internal sealed class PairComparison(ScreenedPair kept, IReadOnlyDictionary<EvidenceGroup, Evidence> evidence)
{
    private const int RelatedShownInRow = 5;

    private static readonly EvidenceGroup[] BirthGroups = [EvidenceGroup.DateOfBirth, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate];

    private static readonly EvidenceGroup[] OtherGroups = [EvidenceGroup.OtherIdentifier, EvidenceGroup.Relationship, EvidenceGroup.CompanyAssociation];

    private static readonly ComparisonStatus[] MostTellingFirst =
        [ComparisonStatus.Exact, ComparisonStatus.Partial, ComparisonStatus.Conflict, ComparisonStatus.Uncertain, ComparisonStatus.ProfileMissing, ComparisonStatus.SubjectMissing];

    private static readonly Dictionary<string, (string Own, string Listed)> FieldsRead = new()
    {
        [ComparisonWords.Country] = (FieldLabels.Nationality, FieldLabels.Citizenship),
        [ComparisonWords.Age] = (FieldLabels.SubjectBirthDate, FieldLabels.ProfileBirthDate),
        [ComparisonWords.Gender] = (FieldLabels.Gender, FieldLabels.Gender),
        [ComparisonWords.Identifier] = (FieldLabels.IdentificationNumber, FieldLabels.IdentificationNumber),
    };

    private readonly ScreenedSubject _subject = kept.Subject;
    private readonly SourceProfile _profile = kept.Profile;

    public IReadOnlyList<ComparisonRow> Rows => field ??= _profile.ProfileKey.IsDocumentFirm ? RowsOfADocumentFirm() : AllRows();

    public IEnumerable<string> Agreeing() => FieldsThatAre(ComparisonStatus.Exact, ComparisonStatus.Partial);

    public IEnumerable<string> Conflicting() => FieldsThatAre(ComparisonStatus.Conflict);

    public IEnumerable<string> Unknown() => FieldsThatAre(ComparisonStatus.SubjectMissing, ComparisonStatus.ProfileMissing, ComparisonStatus.Uncertain);

    private IEnumerable<string> FieldsThatAre(params ComparisonStatus[] statuses) => Rows.Where(r => statuses.Contains(r.Status)).Select(r => r.Field);

    private List<ComparisonRow> AllRows() => [.. ComparedRows().Select(WithUnread)];

    private ComparisonRow WithUnread(ComparisonRow row)
    {
        if (!FieldsRead.TryGetValue(row.Field, out var read)) return row;
        var findings = (row.SubjectValue is null ? _subject.Findings.Where(f => f.Place?.StartsWith(read.Own, StringComparison.Ordinal) == true) : [])
            .Concat(row.ProfileValue is null ? _profile.Findings.Where(f => f.Place == read.Listed) : []);
        var unread = findings.Select(f => f.Code).Intersect(Findings.NotReadable).ToList();
        return unread.Count == 0 ? row : row with { Difference = JoinParts(new[] { row.Difference }.OfType<string>().Concat(unread)) };
    }

    private ComparisonRow[] ComparedRows() =>
    [
        .. NameRows(),
        CountryRow(),
        new(ComparisonWords.Age, _subject.DateOfBirth is { } own ? WithAge(own) : null, NullIfEmpty(Join(_profile.DatesOfBirth.Select(WithAge))),
            StatusOf(EvidenceGroup.DateOfBirth), OfBirthGroups(e => e.Detail), OfBirthGroups(e => e.Note)),
        new(ComparisonWords.Gender, GenderName(_subject.Gender), GenderName(_profile.Gender), StatusOf(EvidenceGroup.Gender), DetailOf(EvidenceGroup.StatedGender), evidence.GetValueOrDefault(EvidenceGroup.StatedGender)?.Note),
        IdentifierRow(),
        new(ComparisonWords.Address, NullIfEmpty(Join(SubjectAddresses())), NullIfEmpty(Join(ProfileAddresses())), StatusOf(EvidenceGroup.Address), DetailOf(EvidenceGroup.Address)),
        new(ComparisonWords.Occupation, NullIfEmpty(Join(SubjectOccupations())), NullIfEmpty(Join(ProfileRoles())), StatusOf(EvidenceGroup.Employment), DetailOf(EvidenceGroup.Employment)),
        OtherRow(),
    ];

    private List<ComparisonRow> RowsOfADocumentFirm()
    {
        var rows = AllRows();
        return [.. rows.Take(2), .. rows.Skip(2).Select(r => r with { ProfileValue = null, Status = ComparisonStatus.ProfileMissing, Difference = null, Note = ComparisonWords.DocumentFirmFieldNotRead })];
    }

    private ComparisonStatus StatusOf(EvidenceGroup group) => evidence.GetValueOrDefault(group)?.Status ?? ComparisonStatus.SubjectMissing;

    private string? DetailOf(EvidenceGroup group) => evidence.GetValueOrDefault(group)?.Detail;

    private ComparisonRow CountryRow()
    {
        var located = _subject.Addresses.Select(a => a.Country).OfType<string>().Distinct().ToList();
        var row = new ComparisonRow(ComparisonWords.Country, WithLocation(_subject.Nationalities, located), WithLocation(_profile.Citizenship, _profile.AddressCountries), StatusOf(EvidenceGroup.Nationality), null);
        if (located.Count == 0 || _profile.AddressCountries.Count == 0) return row;
        return row with { Note = located.Intersect(_profile.AddressCountries).Any() ? ComparisonWords.SameLocationCountry : ComparisonWords.DifferentLocationCountry };
    }

    private ComparisonRow IdentifierRow()
    {
        var entity = evidence.GetValueOrDefault(EvidenceGroup.EntityIdentifier);
        var compared = entity is null ? EvidenceGroup.Document : EvidenceGroup.EntityIdentifier;
        var document = _subject.Identification is { } d ? $"{d.Type} {CjkText.Mask(d.Number)}" : null;
        var taxNumber = _subject.IsEntity && _subject.TaxId is { } tax ? $"{ComparisonWords.TaxNumber} {CjkText.Mask(tax)}" : null;
        return new(ComparisonWords.Identifier, NullIfEmpty(Join(new[] { document, taxNumber }.OfType<string>())),
            NullIfEmpty(Join((_profile.Identifications ?? []).Select(x => $"{x.Type} {CjkText.Mask(x.Number)}"))), StatusOf(compared), DetailOf(compared), entity?.Note);
    }

    private ComparisonRow OtherRow()
    {
        var other = OtherGroups.Select(g => evidence.GetValueOrDefault(g)).OfType<Evidence>().ToList();
        var related = _profile.Relationships.Where(r => !r.IsEmployer()).ToList();
        IEnumerable<string> ofSubject = [.. _subject.ReferenceNumber is { } r ? [$"{ComparisonWords.ReferenceNumber} {CjkText.Mask(r)}"] : (string[])[], .. (_subject.Relatives ?? []).Select(x => $"{x.Relation} {x.Name}")];
        IEnumerable<string> ofProfile = [.. (_profile.OtherIdentifiers ?? []).Select(x => $"{x.Label} {CjkText.Mask(x.Number)}"), .. related.Take(RelatedShownInRow).Select(x => $"{x.Relation} {x.Name}"),
            .. related.Count > RelatedShownInRow ? [string.Format(CultureInfo.InvariantCulture, ComparisonWords.RelatedTotal, related.Count)] : (string[])[]];
        return new(ComparisonWords.Other, NullIfEmpty(Join(ofSubject)), NullIfEmpty(Join(ofProfile)),
            other.Count == 0 ? ComparisonStatus.SubjectMissing : other.Select(x => x.Status).MinBy(x => Array.IndexOf(MostTellingFirst, x)),
            NullIfEmpty(JoinParts(new[] { _subject.ReferenceNumber is null ? null : EvidenceDetails.NotADocument }.Concat(other.Select(x => x.Detail)).OfType<string>().Distinct())));
    }

    private static string? WithLocation(IReadOnlyList<string> nationalities, IReadOnlyList<string> located) =>
        NullIfEmpty(JoinParts(new[] { Join(nationalities), located.Count == 0 ? "" : ComparisonWords.Located(Join(located)) }.Where(x => x.Length > 0)));

    private string WithAge(PartialDate dob)
    {
        var at = new PartialDate(kept.AsOf.Year, kept.AsOf.Month, kept.AsOf.Day);
        var (min, max) = (dob.MinAgeAt(at), dob.MaxAgeAt(at));
        return min < 0 ? dob.ToString() : ComparisonWords.WithAge(dob, min, max);
    }

    private IEnumerable<string> SubjectAddresses() =>
        _subject.Addresses.Select(a => a.IsPostalCodeOnly ? Noted(a.Raw, a.Detail) : a.Normalized ?? a.Raw);

    private IEnumerable<string> ProfileAddresses()
    {
        if (_profile.AddressLines is not { Count: > 0 } lines) return _profile.AddressCountries;
        var oneCountryPerLine = lines.Count == _profile.AddressCountries.Count;
        return oneCountryPerLine ? lines.Zip(_profile.AddressCountries, (l, c) => Noted(l, c)) : lines;
    }

    private IEnumerable<string> SubjectOccupations() =>
        new[] { _subject.Occupation, _subject.Title is { } t ? $"{ComparisonWords.Title} {t}" : null }.OfType<string>()
            .Concat((_subject.Employments ?? []).Select(x => ComparisonWords.Position(x.Title, x.Organization, ComparisonWords.Period(x.From, x.To))));

    private IEnumerable<string> ProfileRoles() =>
        _profile.Roles.Select(r => ComparisonWords.Position(r.Title, r.Organization, ComparisonWords.Period(r.From, r.To)))
            .Concat(_profile.Relationships.Where(r => r.IsEmployer()).Select(r => $"{ComparisonWords.EmployedBy} {r.Name}"));

    private string? OfBirthGroups(Func<Evidence, string?> part) =>
        NullIfEmpty(JoinParts(BirthGroups.Select(g => evidence.GetValueOrDefault(g)).OfType<Evidence>().Select(part).OfType<string>()));

    private ComparisonRow[] NameRows()
    {
        var organisation = evidence.GetValueOrDefault(EvidenceGroup.Name)?.OrganisationNames;
        var (subjectNames, profileNames) = (_subject.Names.ToLookup(CjkText.HasCjk), _profile.Names.ToLookup(CjkText.HasCjk));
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
