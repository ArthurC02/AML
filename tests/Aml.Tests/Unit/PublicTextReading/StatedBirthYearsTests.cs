using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>Who may be left out of a lookup by the birth year (system-overview.md#the-flow-a-lookup), a condition a row.</summary>
[Unit(typeof(StatedBirthYears))]
public class StatedBirthYearsTests
{
    private const string Far = "被告張文華（1950年3月1日生）遭起訴。";

    private static readonly DateOnly Today = new(2026, 12, 4);

    private static bool LeftOut(PageRecord page, string name, int? year, DateOnly? today = null) =>
        StatedBirthYears.LeaveOut(page, LookupPages.Person(page, name), year, today ?? Today);

    // Each page is of 15 June 2026; 1980 is 46 years before it.
    [Theory]
    [InlineData("no birth year is sent", Far, "張文華", null, false)]
    [InlineData("a birth year three years off", "被告張文華（1977年12月31日生）遭起訴。", "張文華", 1980, true)]
    [InlineData("three years off the other way", "被告張文華（1983年1月1日生）遭起訴。", "張文華", 1980, true)]
    [InlineData("two years off can be little more than one", "被告張文華（1978年12月31日生）遭起訴。", "張文華", 1980, false)]
    [InlineData("a year alone, three off", "被告張文華（66年次）遭起訴。", "張文華", 1980, true)]
    [InlineData("a year alone, two off", "被告張文華（67年次）遭起訴。", "張文華", 1980, false)]
    [InlineData("an age whose births are three years off", "被告張文華（49歲）遭起訴。", "張文華", 1980, true)]
    [InlineData("an age whose later birth is two off", "被告張文華（48歲）遭起訴。", "張文華", 1980, false)]
    [InlineData("a younger age, three off", "被告張文華（42歲）遭起訴。", "張文華", 1980, true)]
    [InlineData("a younger age, two off", "被告張文華（43歲）遭起訴。", "張文華", 1980, false)]
    [InlineData("nothing stated", "被告張文華遭起訴。", "張文華", 1980, false)]
    [InlineData("one of two values near", "被告張文華（1950年3月1日生）遭起訴。張文華（46歲）否認。", "張文華", 1980, false)]
    [InlineData("one of two ages near", "被告張文華（76歲）遭起訴。張文華（46歲）否認。", "張文華", 1980, false)]
    [InlineData("both values off", "被告張文華（1950年3月1日生）遭起訴。張文華（76歲）否認。", "張文華", 1980, true)]
    [InlineData("the values lie on both sides", "被告張文華（1950年3月1日生）遭起訴。張文華（20歲）否認。", "張文華", 1980, false)]
    [InlineData("an age at an earlier time", "被告張文華（時年76歲）遭起訴。", "張文華", 1980, false)]
    [InlineData("a two-character name", "被告王明（1950年3月1日生）遭起訴。", "王明", 1980, false)]
    [InlineData("an anonymised name", "張姓男子（76歲）遭起訴。", "張姓男子", 1980, false)]
    [InlineData("a published ID number", "被告張文華（1950年3月1日生，身分證字號A12****789）遭起訴。", "張文華", 1980, false)]
    [InlineData("an age no closed form reads", "被告張文華（1950年3月1日生）遭起訴。張文華約莫三十好幾歲。", "張文華", 1980, false)]
    public void A_person_is_left_out_only_where_every_stated_value_is_far(string condition, string text, string name, int? year, bool leftOut) =>
        Assert.True(leftOut == LeftOut(LookupPages.Of(text, LookupPages.Day), name, year), condition);

    // The bank takes 1899-12-31 and 1900-01-01 for no date, and a day to come for a mistake: nothing is concluded on either.
    [Theory]
    [InlineData(1898, true)]
    [InlineData(1899, false)]
    [InlineData(1900, false)]
    [InlineData(1901, true)]
    [InlineData(2025, true)]
    [InlineData(2026, false)]
    public void A_year_that_holds_a_date_the_bank_does_not_take_as_real_leaves_nobody_out(int year, bool leftOut) =>
        Assert.Equal(leftOut, LeftOut(LookupPages.Of(Far), "張文華", year));

    [Fact]
    public void This_year_leaves_out_again_once_it_is_over() => Assert.True(LeftOut(LookupPages.Of(Far), "張文華", 2026, new(2026, 12, 31)));

    // 76 years before 2026 is 1949 or 1950, far from 1980, wherever the age may count at all.
    [Theory]
    [InlineData("a publication day", 2026, 6, 15, PublicationSource.Metadata, true)]
    [InlineData("a day read from the text", 2026, 6, 15, PublicationSource.Text, true)]
    [InlineData("a month only", 2026, 6, null, PublicationSource.Metadata, false)]
    [InlineData("a year only", 2026, null, null, PublicationSource.Metadata, false)]
    [InlineData("an update date", 2026, 6, 15, PublicationSource.UpdateDate, false)]
    [InlineData("no real publication date", 1985, 6, 15, PublicationSource.Metadata, false)]
    [InlineData("a day still to come, which the bank does not count yet", 2026, 12, 5, PublicationSource.Metadata, false)]
    [InlineData("no date", null, null, null, PublicationSource.Missing, false)]
    public void An_age_counts_only_from_a_publication_day(string condition, int? year, int? month, int? day, PublicationSource source, bool leftOut)
    {
        PartialDate? on = year is { } y ? new PartialDate(y, month, day) : null;

        Assert.True(leftOut == LeftOut(LookupPages.Of("被告張文華（76歲）遭起訴。", on, source), "張文華", 1980), condition);
        // A birth date needs no publication date.
        Assert.True(LeftOut(LookupPages.Of(Far, on, source), "張文華", 1980), condition);
    }

    // Dated a day ahead: the bank counts the age from the next day on, and the person is then in doubt.
    [Fact]
    public void An_age_that_will_count_later_holds_the_person_already() =>
        Assert.False(LeftOut(LookupPages.Of(Far + "張文華（46歲）否認。", new(2026, 12, 5)), "張文華", 1980));

    [Fact]
    public void The_years_run_from_the_earliest_to_the_latest_any_value_allows()
    {
        var page = LookupPages.Of("被告張文華（1950年3月1日生）遭起訴。張文華（70歲）否認。", LookupPages.Day);

        // 70 on 15 June 2026: born from 16 June 1955 to 15 June 1956.
        Assert.Equal(new StatedBirthYears(1950, 1956), StatedBirthYears.Of(page, LookupPages.Person(page, "張文華"), Today));
    }

    [Fact]
    public void A_page_without_its_text_leaves_nobody_out() => Assert.False(LeftOut(LookupPages.Of(Far) with { Text = null }, "張文華", 1980));
}
