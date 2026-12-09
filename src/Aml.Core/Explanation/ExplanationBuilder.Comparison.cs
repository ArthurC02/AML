using Aml.Core.Normalization;
using Aml.Core.Retrieval;
using Aml.Core.Screening;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Explanation;

public static partial class ExplanationBuilder
{
    /// <summary>The nine comparison fields of the bank's screening specification, in its order.</summary>
    internal static readonly IReadOnlyList<string> ComparisonFields =
        ["中文姓名", "英文姓名", "國籍／所在地國家", "年齡（出生日期）", "性別", "證件號碼／統編", "地址", "職業／任職機構", "其他可識別身分資訊"];

    // The full list of related people is in RelatedParties; the row names the first few.
    private const int RelatedShownInRow = 5;

    private static List<ComparisonRow> Comparison(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence> e, DateOnly? asOf)
    {
        ComparisonStatus StatusOf(EvidenceGroup g) => e.TryGetValue(g, out var v) ? v.Status : ComparisonStatus.SubjectMissing;
        string? DetailOf(EvidenceGroup g) => e.TryGetValue(g, out var v) ? v.Detail : null;
        var f = ComparisonFields;
        var subjectCountries = s.Addresses.Select(a => a.Country).OfType<string>().Distinct().ToList();
        // An entity record is compared on its registration or IMO number, a person on the identity document.
        var identifier = e.ContainsKey(EvidenceGroup.EntityIdentifier) ? EvidenceGroup.EntityIdentifier : EvidenceGroup.Document;
        var other = OtherGroups.Select(g => e.GetValueOrDefault(g)).OfType<Evidence>().ToList();
        var related = p.Relationships.Where(r => !r.IsEmployer()).ToList();
        // An organisation pair: each row shows its script's organisation name comparison, computed with the evidence.
        var organisation = e.GetValueOrDefault(EvidenceGroup.Name)?.OrganisationNames;

        List<ComparisonRow> rows =
        [
            NameRow(f[0], s.Names.Where(CjkText.HasCjk), p.Names.Where(CjkText.HasCjk), organisation?.Cjk),
            NameRow(f[1], s.Names.Where(n => !CjkText.HasCjk(n)), p.Names.Where(n => !CjkText.HasCjk(n)), organisation?.Other),
            new(f[2], WithLocation(s.Nationalities, subjectCountries), WithLocation(p.Citizenship, p.AddressCountries), StatusOf(EvidenceGroup.Nationality), null,
                subjectCountries.Count == 0 || p.AddressCountries.Count == 0 ? null : subjectCountries.Intersect(p.AddressCountries).Any() ? "所在地國家相符" : "所在地國家不同"),
            new(f[3], s.DateOfBirth is { } own ? WithAge(own, asOf) : null, NullIfEmpty(Join(p.DatesOfBirth.Select(d => WithAge(d, asOf)))), StatusOf(EvidenceGroup.DateOfBirth),
                DobDifference(e), NullIfEmpty(string.Join("；", new[] { EvidenceGroup.DateOfBirth, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate }.Select(g => e.GetValueOrDefault(g)?.Note).OfType<string>()))),
            new(f[4], Gender(s.Gender), Gender(p.Gender), StatusOf(EvidenceGroup.Gender), DetailOf(EvidenceGroup.StatedGender), e.GetValueOrDefault(EvidenceGroup.StatedGender)?.Note),
            new(f[5], NullIfEmpty(Join(new[] { s.Document is { } d ? $"{d.Type} {CjkText.Mask(d.Number)}" : null, // Only a legal person's tax number is compared (as its registration number), so only that one is shown.
                    s.IsEntity && s.TaxId is { State: ValueState.Present, Value: { } tax } ? $"統編 {CjkText.Mask(tax)}" : null }.OfType<string>())),
                NullIfEmpty(Join((p.Documents ?? []).Select(x => $"{x.Type} {CjkText.Mask(x.Number)}"))), StatusOf(identifier), DetailOf(identifier),
                // An entity identifier's note (names, another number of the registry); a person's document row carries none.
                identifier == EvidenceGroup.EntityIdentifier ? e[identifier].Note : null),
            new(f[6], NullIfEmpty(Join(SubjectAddresses(s))), NullIfEmpty(Join(ProfileAddresses(p))),
                StatusOf(EvidenceGroup.Address), DetailOf(EvidenceGroup.Address)),
            new(f[7], NullIfEmpty(Join(SubjectOccupations(s))), NullIfEmpty(Join(ProfileRoles(p))),
                StatusOf(EvidenceGroup.Employment), DetailOf(EvidenceGroup.Employment)),
            // Reference numbers, relatives, related companies and (for a legal person) its senior managers.
            new(f[8], NullIfEmpty(Join(new[] { s.ReferenceNumber is { } r ? $"參考號碼 {CjkText.Mask(r)}" : null }.OfType<string>().Concat((s.Relatives ?? []).Select(x => $"{x.Relation} {x.Name}")))),
                NullIfEmpty(Join((p.OtherIdentifiers ?? []).Select(x => $"{x.Label} {CjkText.Mask(x.Number)}").Concat(related.Take(RelatedShownInRow).Select(x => $"{x.Relation} {x.Name}"))
                    .Concat(related.Count > RelatedShownInRow ? [$"共 {related.Count} 筆"] : []))),
                other.Count == 0 ? ComparisonStatus.SubjectMissing : other.Select(x => x.Status).MinBy(x => Array.IndexOf(MostTellingFirst, x)),
                NullIfEmpty(string.Join("；", new[] { s.ReferenceNumber is null ? null : EvidenceDetails.NotADocument }.Concat(other.Select(x => x.Detail)).OfType<string>().Distinct()))),
        ];
        // A firm on a page has its name alone: every other row says it is not read for a firm, the Profile side empty.
        return ProfileKeys.IsPageFirm(p.ProfileKey) ? [.. rows.Take(2), .. rows.Skip(2).Select(r => r with { ProfileValue = null, Status = ComparisonStatus.ProfileMissing, Difference = null, Note = PageFirmFieldNotRead })]
            : rows;
    }

    private const string PageFirmFieldNotRead = "網頁只列公司名稱，沒有此欄位，網頁的公司不讀取此欄位";

    private static readonly EvidenceGroup[] OtherGroups = [EvidenceGroup.OtherIdentifier, EvidenceGroup.Relationship, EvidenceGroup.CompanyAssociation];

    // The ninth row holds several groups: it shows the one that says the most.
    private static readonly ComparisonStatus[] MostTellingFirst =
        [ComparisonStatus.Exact, ComparisonStatus.Partial, ComparisonStatus.Conflict, ComparisonStatus.Uncertain, ComparisonStatus.ProfileMissing, ComparisonStatus.SubjectMissing];

    private static string? WithLocation(IReadOnlyList<string> nationalities, IReadOnlyList<string> located) =>
        NullIfEmpty(string.Join("；", new[] { Join(nationalities), located.Count == 0 ? "" : $"所在地 {Join(located)}" }.Where(x => x.Length > 0)));

    // A birth date known to the year gives two possible ages.
    private static string WithAge(PartialDate dob, DateOnly? asOf)
    {
        if (asOf is not { } day) return dob.ToString();
        var at = new PartialDate(day.Year, day.Month, day.Day);
        var (min, max) = (dob.MinAgeAt(at), dob.MaxAgeAt(at));
        // A birth date in the analysis year or later gives no age worth showing.
        return min < 0 ? dob.ToString() : $"{dob}（{(min == max ? $"{max}" : $"{min}～{max}")} 歲）";
    }

    private static IEnumerable<string> SubjectAddresses(ScreenedSubject s) =>
        s.Addresses.Select(a => a.State == ValueState.Present ? a.Normalized ?? a.Raw : $"{a.Raw}（{a.Detail}）");

    private static IEnumerable<string> ProfileAddresses(SourceProfile p)
    {
        if (p.AddressLines is not { Count: > 0 } lines) return p.AddressCountries;
        var oneCountryPerLine = lines.Count == p.AddressCountries.Count;
        return oneCountryPerLine ? lines.Zip(p.AddressCountries, (l, c) => $"{l}（{c}）") : lines;
    }

    private static IEnumerable<string> SubjectOccupations(ScreenedSubject s) =>
        new[] { s.Occupation, s.Title is { } t ? $"職稱 {t}" : null }.OfType<string>().Concat((s.Employments ?? []).Select(x => Position(x.Title, x.Organization, x.From)));

    private static IEnumerable<string> ProfileRoles(SourceProfile p) =>
        p.Roles.Select(r => Position(r.Title, r.Organization, r.From))
            .Concat(p.Relationships.Where(r => r.IsEmployer()).Select(r => $"受僱於 {r.Name}"));

    private static string Position(string? title, string organization, PartialDate? from) =>
        $"{title}，{organization}" + (from is { } f ? $"（{f} 起）" : "");

    // The table's "DOB or age" row: the DOB code, then the code of any age stated in news; the age itself is the row's Note.
    // The Profile's reader finding PROFILE_MULTIPLE_DOB (any two dates) is a data-quality finding, not this row's: the row
    // carries it only where the evidence does (scattered dates).
    private static string? DobDifference(IReadOnlyDictionary<EvidenceGroup, Evidence> e)
    {
        var parts = new List<string>();
        if (e.TryGetValue(EvidenceGroup.DateOfBirth, out var dob) && dob.Detail is not null) parts.Add(dob.Detail);
        if (e.TryGetValue(EvidenceGroup.StatedAge, out var age) && age.Detail is not null) parts.Add(age.Detail);
        if (e.TryGetValue(EvidenceGroup.StatedBirthDate, out var stated) && stated.Detail is not null) parts.Add(stated.Detail);
        return parts.Count == 0 ? null : string.Join("；", parts);
    }

    private static ComparisonRow NameRow(string field, IEnumerable<string> subject, IEnumerable<string> profile, OrganisationNameComparison? organisation)
    {
        var sv = subject.ToList();
        var pv = profile.ToList();
        var (status, detail) = organisation?.AsEvidence ?? NameComparison.CompareNames(sv, pv);
        return new(field, NullIfEmpty(Join(sv)), NullIfEmpty(Join(pv)), status, detail);
    }
}
