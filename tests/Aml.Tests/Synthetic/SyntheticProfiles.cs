using Aml.Core.Cases.Conditions;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Synthetic;

public sealed partial class SyntheticCaseGenerator
{
    private sealed record Listed(RecordKind Kind, Person Person, bool Same, List<string> Tags)
    {
        public bool OnList => Kind is RecordKind.Sanction or RecordKind.Pep or RecordKind.Rca or RecordKind.WantedList;
    }

    private sealed record ListedNames(List<string> Chinese, (string Given, string Surname) Roman, List<string> Alias)
    {
        public List<string> All => [.. Chinese, $"{Roman.Surname} {Roman.Given}", .. Alias];
    }

    private sealed record ListedProfile(string Id, bool OnList, ListedNames Names, Gender? Gender, List<PartialDate> Dobs, List<string> Citizenship,
        List<(string Type, string Number)> Identifications, string? Address, (string Main, string? Sub) Category, string? Official, List<string> Roles, List<string> Relationships);

    private (CandidateTruth, string File, string? News) Candidate(Person customer, Listed l, bool html)
    {
        var id = $"7{(int)l.Kind}{++profileSeq:000000}";
        if (!l.Same) l.Tags.Add(StrangerTag(l.Person, customer));
        var profile = ProfileOf(id, l);
        var delisted = l.Tags.Contains("sanction:delisted");
        if (P(a.FlagsSet)) l.Tags.Add("flags");
        var (stage, published, news) = NewsOf(l);
        var expected = new ExpectedProfile(profile.Names.All, profile.Gender, profile.Dobs, profile.Citizenship.Select(_ => "TW").ToList(), profile.Identifications.Select(d => d.Number).ToList(),
            OfficialStatus(profile.Official, delisted), published);
        var truth = new CandidateTruth(id, l.Kind, l.Same, ListTypeOf(l.Kind), !delisted, stage, l.Tags, expected, profile.Names.All.Count > 1 ? 2 : 1);
        return (truth, ProfileFile(profile, html), news);
    }

    private static string? OfficialStatus(string? official, bool delisted)
    {
        if (delisted) return "Delisted";
        return official is null ? null : "Active";
    }

    private ListedProfile ProfileOf(string id, Listed l)
    {
        var c = a.Profile[l.Kind];
        var names = NamesOf(l);
        var dobs = DobsOf(l);
        var gender = P(c.Gender) ? l.Person.Gender : (Gender?)null;
        List<string> citizenship = P(c.Citizenship) ? ["Taiwan"] : [];
        var identifications = IdentificationsOf(l);
        var address = P(c.Address) ? AddressOf(l) : null;
        var category = CategoryOf(l);
        var official = OfficialOf(l);
        return new(id, l.OnList, names, gender, dobs, citizenship, identifications, address, category, official, RolesOf(l, former: category.Sub is not null), RelationshipsOf(l.Kind));
    }

    private string AddressOf(Listed l) => l.Same && P(a.OldAddress) ? $"{Pick(Roads)}{r.Next(1, 300)}號" : $"{l.Person.Road}{l.Person.No}號";

    private ListedNames NamesOf(Listed l)
    {
        var p = l.Person;
        var roman = (p.RomanGiven, p.RomanSurname);
        if (l.Same && l.OnList && P(a.NameRomanizedOnly)) l.Tags.Add("name:romanized-only");
        else if (l.Same && l.OnList && P(a.NamePinyin)) l.Tags.Add("name:pinyin");
        else if (l.Same && P(a.NameSimplified)) l.Tags.Add("name:simplified");
        else if (l.Same && P(a.NameAlias)) l.Tags.Add("name:alias");
        return l.Tags.FirstOrDefault() switch
        {
            "name:romanized-only" => new([], roman, []),
            "name:pinyin" => new([], (p.PinyinGiven, p.PinyinSurname), []),
            "name:simplified" => new([p.Hans], roman, []),
            "name:alias" => new([(NewPerson() with { Surname = p.Surname, Gender = p.Gender }).Hant], roman, [p.Hant]),
            _ => new([p.Hant], roman, []),
        };
    }

    private List<PartialDate> DobsOf(Listed l)
    {
        var (c, d) = (a.Profile[l.Kind], l.Person.Dob);
        if (!P(c.Dob)) return [];
        if (l.Same && P(a.ProfileDobTypo)) { d = new PartialDate(d.Year, d.Month, d.Day == 28 ? 1 : d.Day + 1); l.Tags.Add("dob:typo"); }
        var dob = AtDrawnPrecision(d, c.DobDay, c.DobMonth);
        l.Tags.Add("dob:" + dob.Precision.ToString().ToLowerInvariant());
        return [dob];
    }

    private PartialDate AtDrawnPrecision(PartialDate d, double day, double month)
    {
        var u = r.NextDouble();
        if (u < day) return d;
        return u < day + month ? new PartialDate(d.Year, d.Month) : new PartialDate(d.Year);
    }

    private List<(string Type, string Number)> IdentificationsOf(Listed l)
    {
        if (!P(a.Profile[l.Kind].Identification)) return [];
        if (P(0.5)) return [("National ID", l.Person.NationalId)];
        var renewed = l.Same && P(a.PassportRenewed);
        if (renewed) l.Tags.Add("document:renewed");
        return [("Passport", renewed ? $"3{r.Next(10_000_000, 99_999_999)}" : l.Person.Passport)];
    }

    private (string Main, string? Sub) CategoryOf(Listed l)
    {
        var former = l.Kind == RecordKind.Pep && P(a.FormerPep);
        if (former) l.Tags.Add("pep:former");
        return l.Kind switch
        {
            RecordKind.Sanction => ("Sanctions Lists", null),
            RecordKind.Pep => ("Politically Exposed Person (PEP)", former ? "Former PEP" : null),
            RecordKind.Rca => ("Relative or Close Associate (RCA)", "Spouse of PEP"),
            RecordKind.WantedList => ("Other Official List", null),
            _ => ("Special Interest Person (SIP)", "Fraud"),
        };
    }

    private string? OfficialOf(Listed l)
    {
        var delisted = l.Kind == RecordKind.Sanction && P(a.SanctionDelisted);
        if (delisted) l.Tags.Add("sanction:delisted");
        return l.Kind switch
        {
            RecordKind.Sanction => $"Sample Ministry of Finance\tSample Sanctions List\t{(delisted ? "Delisted" : "Active")}\t2024/5/1\t-",
            RecordKind.WantedList => "Sample Police Agency\tWanted Persons List\tActive\t2025/3/1\tFraud",
            _ => null,
        };
    }

    private List<string> RolesOf(Listed l, bool former)
    {
        if (l.Kind != RecordKind.Pep) return [];
        var from = new PartialDate(l.Person.Dob.Year + 30 + r.Next(15), 2);
        return [$"1\t立法委員\t立法院\t{from.Year}/{from.Month}\t{(former ? $"{from.Year + 4}/1" : "")}"];
    }

    private List<string> RelationshipsOf(RecordKind kind) =>
        kind == RecordKind.Rca ? [$"1\t7999{r.Next(1000, 9999)}\t{NewPerson().Hant}\tPerson\tHusband"] : [];

    private static ListType ListTypeOf(RecordKind kind) => kind switch
    {
        RecordKind.Sanction => ListType.Sanction,
        RecordKind.Pep => ListType.Pep,
        RecordKind.Rca => ListType.Rca,
        RecordKind.WantedList => ListType.OfficialWantedList,
        _ => ListType.AdverseMedia,
    };
}
