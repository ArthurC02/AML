using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Integration.PublicTextReading;

/// <summary>
/// The lookup's narrowing against the bank's own decision on the same page (system-overview.md#the-flow-a-lookup): a person is
/// left out for a birth year only where the bank concludes NO_MATCH by the stated values for every day of that year, on the day
/// of the lookup and later, and everywhere it does but between values on both sides and beside a published ID number.
/// </summary>
[Integration(typeof(StatedBirthYears))]
public class LookupNarrowingSweepTests
{
    // {0} is the name.
    private static readonly string[] BirthDates =
        ["", "被告{0}（1950年3月1日生）遭起訴。", "被告{0}（1950年12月31日生）遭起訴。", "被告{0}（66年次）遭起訴。", "被告{0}（民國70年1月生）遭起訴。", "被告{0}（1980年2月29日生）遭起訴。",
            "被告{0}（2027年1月1日生）遭起訴。"];

    private static readonly string[] Ages =
        ["", "被告{0}（20歲）遭起訴。", "被告{0}（43歲）遭起訴。", "被告{0}（46歲）遭起訴。", "被告{0}（49歲）遭起訴。", "被告{0}（76歲）遭起訴。", "76歲的{0}遭起訴。", "被告{0}（時年76歲）遭起訴。",
            "被告歐陽{0}（76歲）遭起訴。", "76歲的{0}明遭起訴。", "被告{0}約莫三十好幾歲。", "被告{0}（30至40歲）遭起訴。", "被告{0}（76歲）遭起訴。{0}（46歲）否認。", "被告{0}（76歲）遭起訴。{0}（70歲）否認。"];

    // What a page may say of the person beside a birth, all of it agreeing with the customer below, and other persons of the page.
    private static readonly string[] Facts =
        ["", "{0}（男，住臺北市大安區，律師，任職於大同股份有限公司），配偶林雅婷。", "{0}（女）遭羈押。", "{0}（身分證字號A123456789）遭起訴。", "{0}（身分證字號A12****789）遭起訴。",
            "共犯林雅婷（46歲）與陳志明（1980年5月1日生）、王小明（20歲）亦遭起訴。"];

    private static readonly (PartialDate? On, PublicationSource Source)[] Published =
        [(new(2026, 6, 15), PublicationSource.Metadata), (new(2024, 2, 29), PublicationSource.Text), (new(2026, 1, 1), PublicationSource.Metadata), (new(2025, 12, 31), PublicationSource.Metadata),
            (new(2026, 12, 5), PublicationSource.Metadata), (new(2026, 6), PublicationSource.Metadata), (new(2026), PublicationSource.Metadata), (new(2026, 6, 15), PublicationSource.UpdateDate),
            (new(1985, 6, 15), PublicationSource.Metadata), (null, PublicationSource.Missing)];

    // The last two are never concluded on, whatever the date.
    private static readonly string[] OtherNames = ["Chang Wen-hua", "王明", "張姓男子"];

    private static ScreenedSubject Customer(PartialDate birth, bool everyField) =>
        new ScreenedSubject(SubjectRole.Customer, null, ["張文華", "Chang Wen-hua"], Gender.Male, birth, ["TW"], null, null, null, null, [], []) is var plain && !everyField ? plain
        : plain with
        {
            Document = new("TW_NATIONAL_ID", "A123456789", "TW"),
            Occupation = "律師",
            Addresses = [new("RESIDENCE", "臺北市大安區", "臺北市大安區", "TW")],
            Employments = [new("大同股份有限公司", "律師", new(2010, 1, 1), null)],
            Relatives = [new("林雅婷", "配偶")],
        };

    // The day of the lookup, and for a page with a later date a year on, when it is a date like any other.
    private static DateOnly[] Analysed(PageRecord page) =>
        page.PublishedOn is { Month: 12, Day: 5 } || page.Text!.Contains("2027", StringComparison.Ordinal) ? [new(2026, 12, 4), new(2027, 12, 4)] : [new(2026, 12, 4)];

    // The bank's test is a distance in time, so a year's first and last day bound it; 29 February is its one odd place.
    private static IEnumerable<PartialDate> Births(int year) =>
        [new(year, 1, 1), .. DateTime.IsLeapYear(year) ? [new PartialDate(year, 2, 29)] : Array.Empty<PartialDate>(), new(year, 12, 31)];

    // A value holds a person open for at least four birth years on end, so each fourth year meets every value; the years within
    // four of the range show its edges. Beside them the years of the dates the bank takes for none, and the first it takes.
    private static IEnumerable<int> Years(StatedBirthYears? stated) =>
        Enumerable.Range(0, 24).Select(n => 1934 + 4 * n).Concat([1800, 1898, 1899, 1900, 1901, 2025])
            .Union(stated is { } s ? Enumerable.Range(-4, 9).SelectMany(d => new[] { s.Min + d, s.Max + d }) : []).Where(year => year <= 2026);

    private static PageRecord Page(string name, string text, (PartialDate? On, PublicationSource Source) published) =>
        LookupPages.Naming(name, LookupPages.Of(string.Format(null, "本案由檢察官偵辦。" + text + "證人{0}到庭。", name), published.On, published.Source));

    [Fact]
    public void Nobody_is_left_out_whom_the_bank_would_not_conclude_no_match_on()
    {
        var plain = from birth in BirthDates from age in Ages from published in Published select (Page: Page("張文華", birth + age, published), EveryField: false);
        var others = from birth in BirthDates from age in Ages from name in OtherNames select (Page: Page(name, birth + age, Published[0]), EveryField: false);
        var facts = from birth in BirthDates[..2] from age in Ages from fact in Facts select (Page: Page("張文華", birth + age + fact, Published[0]), EveryField: true);
        var compared = plain.Concat(others).Concat(facts).ToList();

        var checks = compared.AsParallel().SelectMany(c => c.Page.Persons!.Select(person => Compare(c.Page, person, c.EveryField))).ToList();

        Assert.Equal((7 * 14 * 13) + (2 * 14 * 6), compared.Count);
        var problems = checks.SelectMany(c => c.Problems).ToList();
        Assert.True(problems.Count == 0, $"{problems.Count}: {string.Join('\n', problems.Take(5))}");
        // Both answers were met, and the values on both sides of a year.
        Assert.All([checks.Sum(c => c.LeftOut), checks.Sum(c => c.Returned), checks.Sum(c => c.Between)], n => Assert.InRange(n, 1, int.MaxValue));
        TestContext.Current.SendDiagnosticMessage($"{compared.Count} pages, {checks.Count} persons, {checks.Sum(c => c.Decided)} decisions; left out {checks.Sum(c => c.LeftOut)} person-years, returned "
            + $"{checks.Sum(c => c.Returned)}, of them concluded by the bank between two values or beside an ID number {checks.Sum(c => c.Between)}");
    }

    private sealed record Checked(List<string> Problems, int LeftOut, int Returned, int Between, int Decided);

    private static Checked Compare(PageRecord page, PagePerson person, bool everyField)
    {
        var (profile, news) = (PageCandidates.Profile(person), PageCandidates.News(page, person));
        // The page's text is read once, as the policy reads it.
        var read = NewsStated.Read(news.Text, profile.Names);
        bool Concludes(PartialDate birth, DateOnly on) => IdentityDecisionPolicy.Decide(Customer(birth, everyField), profile, [news], [read], on)
            is { Decision: IdentityDecision.NoMatch, HardConflict: ReasonCodes.StatedDobConflict };
        var analysed = Analysed(page);
        var stated = analysed.Select(on => StatedBirthYears.Of(page, person, on)).ToList();
        // On the last day every value that ever counts does.
        var years = Years(stated[^1]).ToList();
        var bank = years.ToDictionary(year => year, year => analysed.Select(on => Births(year).All(birth => Concludes(birth, on))).ToList());
        // Values on both sides hold the years between them; an ID number holds the person whatever is stated.
        bool Held(int year, StatedBirthYears? values) => person.Identifiers.Any(i => i.Kind == NewsIdentifierKind.IdNumber) || (values is { } s && year > s.Min && year < s.Max);
        var checks = (from year in years
                      from day in Enumerable.Range(0, analysed.Length)
                      select (Year: year, On: analysed[day], Stated: stated[day], LeftOut: StatedBirthYears.LeaveOut(page, person, year, analysed[day]), Bank: bank[year].Skip(day).All(concluded => concluded))).ToList();
        return new([.. checks.Where(c => c.LeftOut ? !c.Bank : c.Bank && !Held(c.Year, c.Stated)).Select(c => $"{c.Year}, left out {c.LeftOut} on {c.On}, {c.Stated}, {page.PublishedOn}: {person.Name} in {page.Text}")],
            checks.Count(c => c.LeftOut), checks.Count(c => !c.LeftOut), checks.Count(c => !c.LeftOut && c.Bank), years.Sum(y => Births(y).Count()) * analysed.Length);
    }
}
