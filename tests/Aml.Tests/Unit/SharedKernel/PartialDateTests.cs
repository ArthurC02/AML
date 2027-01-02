using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(PartialDate))]
public class PartialDateTests
{
    private static PartialDate D(int y, int? m, int? d) => new(y, m, d);

    [Theory]
    [InlineData("1990/13/45")]
    [InlineData("2023/2/29")]
    [InlineData("31 Feb 1980")]
    [InlineData("1799")]
    [InlineData("9999/1/1")]
    [InlineData("1900-01-01")]
    [InlineData("1899-12-31")]
    [InlineData("民國0年1月1日")]
    public void A_day_that_never_was_or_a_placeholder_date_is_no_date(string raw) => Assert.Null(PartialDate.Parse(raw));

    [Theory]
    [InlineData("1970/00/15")]
    [InlineData("0 March 1950")]
    [InlineData("1980年0月0日")]
    [InlineData("1980.05.00")]
    [InlineData("19800500")]
    [InlineData("1980-5-0")]
    [InlineData("1980-00")]
    public void A_zero_part_means_unknown_only_as_00_in_a_whole_date_with_dashes_or_slashes(string raw) => Assert.Null(PartialDate.Parse(raw));

    [Theory]
    [InlineData("abc")]
    [InlineData("62/6/12")]
    [InlineData("04-Mar-80")]
    [InlineData("04-03-1980")]
    [InlineData("1950-01-01 1980-05-20")]
    [InlineData("DOB: 1980-05-20")]
    [InlineData("circa Mar 1980")]
    [InlineData("Abc 1980")]
    [InlineData("04 March. 1980")]
    [InlineData("04 Marc 1980")]
    [InlineData("069/05")]
    [InlineData("069-05-20")]
    [InlineData("105/05/20")]
    [InlineData("106.05.09")]
    [InlineData("民國69")]
    [InlineData("民國69年5")]
    [InlineData("民國69年5月20")]
    [InlineData("1980年5月20")]
    [InlineData("民國69年 10, 1985")]
    public void A_cell_not_written_wholly_as_one_date_in_an_accepted_form_is_no_date(string raw) => Assert.Null(PartialDate.Parse(raw));

    [Theory]
    [InlineData("1970/00/00", "1970", DatePrecision.Year)]
    [InlineData("1970/5/00", "1970-05", DatePrecision.Month)]
    [InlineData("1973/6/12 00:00:00", "1973-06-12", DatePrecision.Day)]
    [InlineData("民國62年6月", "1973-06", DatePrecision.Month)]
    [InlineData("2024/2/29", "2024-02-29", DatePrecision.Day)]
    [InlineData("1800", "1800", DatePrecision.Year)]
    [InlineData("１９７０－０５", "1970-05", DatePrecision.Month)]
    [InlineData("1980年5月20日", "1980-05-20", DatePrecision.Day)]
    [InlineData("19800520", "1980-05-20", DatePrecision.Day)]
    [InlineData("民國 69 年 5 月 20 日", "1980-05-20", DatePrecision.Day)]
    [InlineData("12 March 1950", "1950-03-12", DatePrecision.Day)]
    [InlineData("04-Mar-1980", "1980-03-04", DatePrecision.Day)]
    [InlineData("4/MAR/1980", "1980-03-04", DatePrecision.Day)]
    [InlineData("Mar 1980", "1980-03", DatePrecision.Month)]
    [InlineData("Mar-1980", "1980-03", DatePrecision.Month)]
    [InlineData("4 JAN 1980", "1980-01-04", DatePrecision.Day)]
    [InlineData("4 feb. 1980", "1980-02-04", DatePrecision.Day)]
    [InlineData("Aug. 4, 1980", "1980-08-04", DatePrecision.Day)]
    [InlineData("4 Sept 1980", "1980-09-04", DatePrecision.Day)]
    [InlineData("4 Dec 1980", "1980-12-04", DatePrecision.Day)]
    [InlineData("1980-05-20T10:00:00+08:00", "1980-05-20", DatePrecision.Day)]
    [InlineData("2026/9/10 下午 01:00:15", "2026-09-10", DatePrecision.Day)]
    [InlineData("2026-12-31", "2026-12-31", DatePrecision.Day)]
    [InlineData("012/05/20", "1923-05-20", DatePrecision.Day)]
    [InlineData("民國69年", "1980", DatePrecision.Year)]
    public void Valid_dates_keep_their_precision(string raw, string expected, DatePrecision precision)
    {
        var d = PartialDate.Parse(raw)!.Value;
        Assert.Equal((expected, precision), (d.ToString(), d.Precision));
    }

    [Theory]
    [InlineData("1980/05/20 / 1950/01/01", "1980-05-20,1950-01-01")]
    [InlineData("1950-01-01 1980-05-20", "1950-01-01,1980-05-20")]
    [InlineData("1980-05-20", "1980-05-20")]
    [InlineData("1950-01-01 (est.)", null)]
    [InlineData("1950-01-01 99:99", null)]
    [InlineData("1950-01-01 23:45 PM", null)]
    [InlineData("1980-05-20 1900-01-01", null)]
    [InlineData("1980-05-20 1980-05-20", "1980-05-20")]
    [InlineData("1980-05-20 1980/05/20 1950-01-01", "1980-05-20,1950-01-01")]
    [InlineData("民國69年 12 1980", null)]
    [InlineData("", null)]
    public void A_cell_reads_as_every_date_it_holds(string raw, string? expected) =>
        Assert.Equal(expected, PartialDate.ParseAll(raw) is { } dates ? string.Join(",", dates) : null);

    [Theory]
    [InlineData(1980, 2, 30)]
    [InlineData(1980, 13, null)]
    [InlineData(1980, null, 5)]
    [InlineData(0, null, null)]
    [InlineData(10000, null, null)]
    public void A_date_with_a_month_or_day_that_does_not_exist_cannot_be_built(int year, int? month, int? day) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new PartialDate(year, month, day));

    [Fact]
    public void Copying_a_leap_day_cannot_set_a_non_leap_year()
    {
        var date = new PartialDate(1980, 2, 29);
        Assert.Throws<ArgumentOutOfRangeException>(() => date with { Year = 1981 });
        Assert.Equal(new DateOnly(1984, 2, 29), (date with { Year = 1984 }).LatestDay);
    }

    [Theory]
    [InlineData(2026, 12, 1, true, true)]
    [InlineData(2026, 12, 2, true, false)]
    [InlineData(2026, 12, null, true, true)]
    [InlineData(2027, null, null, true, false)]
    [InlineData(9999, 12, 31, false, false)]
    [InlineData(1, 1, 1, false, false)]
    [InlineData(1970, 1, 1, true, true)]
    [InlineData(1900, null, null, false, false)]
    [InlineData(1900, 1, null, false, false)]
    [InlineData(1899, 12, null, false, false)]
    [InlineData(1899, null, null, false, false)]
    [InlineData(1898, null, null, true, true)]
    [InlineData(1900, 1, 1, false, false)]
    public void A_real_date_is_no_placeholder_and_not_after_the_analysis_date(int year, int? month, int? day, bool withoutAsOf, bool withAsOf)
    {
        var d = new PartialDate(year, month, day);
        Assert.Equal((withoutAsOf, withAsOf), (d.IsRealDate(), d.IsRealDate(new DateOnly(2026, 12, 1))));
    }

    [Theory]
    [InlineData(2014, null, null, 14)]
    [InlineData(2014, 4, null, 13)]
    [InlineData(2014, 6, 1, 14)]
    [InlineData(2014, 5, null, 14)]
    [InlineData(2014, 5, 19, 13)]
    [InlineData(2014, 5, 20, 14)]
    public void Max_age_at_counts_the_birthday_only_when_it_can_have_passed(int y, int? m, int? d, int age) =>
        Assert.Equal(age, D(2000, 5, 20).MaxAgeAt(D(y, m, d)));

    [Theory]
    [InlineData("1989", "1990", true)]
    [InlineData("1991", "1990", false)]
    [InlineData("1990-04", "1990-05", true)]
    [InlineData("1990-06", "1990-05", false)]
    [InlineData("1990", "1990-06", false)]
    [InlineData("1990-05-01", "1990-05-02", true)]
    [InlineData("1990-05-02", "1990-05-01", false)]
    [InlineData("1990-05-01", "1990-05-01", false)]
    [InlineData("1990-05", "1990-05-03", false)]
    [InlineData("1990-05-01", "1990-05", false)]
    public void Before_holds_only_when_every_date_one_can_be_precedes_every_date_the_other_can(string one, string other, bool before) =>
        Assert.Equal(before, PartialDate.Parse(one)!.Value.IsBefore(PartialDate.Parse(other)!.Value));
}
