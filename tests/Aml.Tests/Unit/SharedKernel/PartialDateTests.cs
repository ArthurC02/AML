using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.SharedKernel;

/// <summary>A date of year, month or day precision: what is read as one, what can be built, and the ages it allows.</summary>
[Unit(typeof(PartialDate))]
public class PartialDateTests
{
    private static PartialDate D(int y, int? m = null, int? d = null) => new(y, m, d);

    [Theory]
    [InlineData("1990/13/45")]
    [InlineData("2023/2/29")]
    [InlineData("62/6/12")]       // a ROC year without 民國 is never guessed
    [InlineData("1799")]
    [InlineData("9999/1/1")]      // a placeholder year
    [InlineData("1970/00/15")]
    [InlineData("1970/4/31")]
    [InlineData("abc")]
    // Not a date: placeholders, a year of 0 or 9999, a day that does not exist.
    [InlineData("1900-01-01")]
    [InlineData("1900-00-00")]
    [InlineData("1899-12-30")]
    [InlineData("1899-12-31")]
    [InlineData("0001-01-01")]
    [InlineData("9999-12-31")]
    [InlineData("1980-02-30")]
    // ROC year 0.
    [InlineData("民國0年1月1日")]
    [InlineData("民國00年00月00日")]
    // A cell holding more than one date: a time may follow, nothing else; two dates are not one.
    [InlineData("1950-01-01 1980-05-20")]
    [InlineData("1950-01-01 (est.)")]
    [InlineData("1950-01-01 ?")]
    [InlineData("1985/01/01 2010/01/01")]
    // Forms not read.
    [InlineData("69/05/20")]
    [InlineData("DOB: 1980-05-20")]
    [InlineData("04 March. 1980")]    // a full stop only after a short month name
    [InlineData("04 Marc 1980")]
    [InlineData("04-Mar-1980")]
    [InlineData("31 Feb 1980")]
    // A leading-zero ROC year is three parts with / only; a ROC year of 100 or more needs 民國.
    [InlineData("010.05")]
    [InlineData("069-05")]
    [InlineData("069/05")]
    [InlineData("069-05-20")]
    [InlineData("069.05.20")]
    [InlineData("105/05/20")]
    // A 0 month or day outside the zero-padded numeric form with - or /.
    [InlineData("0 March 1950")]
    [InlineData("March 0, 1950")]
    [InlineData("1980年5月0日")]
    [InlineData("1980年0月0日")]
    [InlineData("民國69年0月0日")]
    [InlineData("1980.05.00")]
    [InlineData("19800500")]
    [InlineData("1980-5-0")]
    [InlineData("1980-00")]
    // 民國 needs 年, a month 月 and a day 日; nothing is read from a loose number after it.
    [InlineData("民國69")]
    [InlineData("民國69年5")]
    [InlineData("民國69年5月20")]
    [InlineData("1980年5月20")]
    [InlineData("民國69年 10, 1985")]
    // Placeholders written coarser or with zeros.
    [InlineData("1900")]
    [InlineData("1900-01")]
    [InlineData("1900-01-00")]
    [InlineData("1899-12")]
    [InlineData("1899-12-00")]
    [InlineData("1899")]
    [InlineData("1899-00-00")]
    public void Invalid_dates_are_null(string raw) => Assert.Null(PartialDate.Parse(raw));

    [Theory]
    [InlineData("1970/00/00", "1970", DatePrecision.Year)]
    [InlineData("1970/5/00", "1970-05", DatePrecision.Month)]
    [InlineData("1973/6/12 00:00:00", "1973-06-12", DatePrecision.Day)]
    [InlineData("民國62年6月12日", "1973-06-12", DatePrecision.Day)]
    [InlineData("民國62年6月", "1973-06", DatePrecision.Month)]
    [InlineData("2024/2/29", "2024-02-29", DatePrecision.Day)]
    [InlineData("1800", "1800", DatePrecision.Year)]
    [InlineData("１９７３／６／１２", "1973-06-12", DatePrecision.Day)]
    [InlineData("１９７０－０５", "1970-05", DatePrecision.Month)]
    // Forms read.
    [InlineData("1980年5月20日", "1980-05-20", DatePrecision.Day)]
    [InlineData("1980.05.20", "1980-05-20", DatePrecision.Day)]
    [InlineData("19800520", "1980-05-20", DatePrecision.Day)]
    [InlineData("民國 69 年 5 月 20 日", "1980-05-20", DatePrecision.Day)]
    [InlineData("069/05/20", "1980-05-20", DatePrecision.Day)]   // a leading zero makes a three-digit ROC year
    [InlineData("12 March 1950", "1950-03-12", DatePrecision.Day)]
    [InlineData("March 12, 1950", "1950-03-12", DatePrecision.Day)]
    [InlineData("04 Mar 1980", "1980-03-04", DatePrecision.Day)]
    [InlineData("Mar 12, 1950", "1950-03-12", DatePrecision.Day)]
    [InlineData("4 JAN 1980", "1980-01-04", DatePrecision.Day)]
    [InlineData("4 feb. 1980", "1980-02-04", DatePrecision.Day)]
    [InlineData("4 Apr 1980", "1980-04-04", DatePrecision.Day)]
    [InlineData("4 May 1980", "1980-05-04", DatePrecision.Day)]
    [InlineData("4 Jun 1980", "1980-06-04", DatePrecision.Day)]
    [InlineData("4 Jul 1980", "1980-07-04", DatePrecision.Day)]
    [InlineData("Aug. 4, 1980", "1980-08-04", DatePrecision.Day)]
    [InlineData("4 Sep 1980", "1980-09-04", DatePrecision.Day)]
    [InlineData("4 Sept 1980", "1980-09-04", DatePrecision.Day)]
    [InlineData("Sept. 4, 1980", "1980-09-04", DatePrecision.Day)]
    [InlineData("4 Oct 1980", "1980-10-04", DatePrecision.Day)]
    [InlineData("4 Nov 1980", "1980-11-04", DatePrecision.Day)]
    [InlineData("4 Dec 1980", "1980-12-04", DatePrecision.Day)]
    // A time after the date; a date after today is still a date here, the analysis date bounds it (IsRealDate).
    [InlineData("1980-05-20T10:00:00+08:00", "1980-05-20", DatePrecision.Day)]
    [InlineData("2026/9/10 下午 01:00:15", "2026-09-10", DatePrecision.Day)]
    [InlineData("2026-12-31", "2026-12-31", DatePrecision.Day)]
    // 1970-01-01 and every 1970 date are real; a zero-padded 00 with - or / lowers the precision.
    [InlineData("1970-01-01", "1970-01-01", DatePrecision.Day)]
    [InlineData("1970-00-00", "1970", DatePrecision.Year)]
    [InlineData("1980-05-00", "1980-05", DatePrecision.Month)]
    [InlineData("1980/00/00", "1980", DatePrecision.Year)]
    [InlineData("012/05/20", "1923-05-20", DatePrecision.Day)]
    [InlineData("民國69年", "1980", DatePrecision.Year)]
    // The same date written twice in one cell is one date.
    [InlineData("1980-05-20 1980-05-20", "1980-05-20", DatePrecision.Day)]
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
    [InlineData("1980-05-20 1900-01-01", null)]   // a placeholder in the cell leaves the cell unparseable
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

    // The analysis date bounds a date to the day; without it only the placeholder and calendar checks apply.
    [Theory]
    [InlineData(2026, 12, 1, true, true)]
    [InlineData(2026, 12, 2, true, false)]
    [InlineData(2026, 12, null, true, true)]
    [InlineData(2027, null, null, true, false)]
    [InlineData(2099, 1, 1, true, false)]
    [InlineData(9999, 12, 31, false, false)]
    [InlineData(1, 1, 1, false, false)]
    [InlineData(1970, 1, 1, true, true)]
    [InlineData(1900, null, null, false, false)]
    [InlineData(1900, 1, null, false, false)]
    [InlineData(1899, 12, null, false, false)]
    [InlineData(1899, null, null, false, false)]
    [InlineData(1898, null, null, true, true)]
    [InlineData(1900, 1, 1, false, false)]
    [InlineData(1980, 5, 20, true, true)]
    public void A_real_date_is_no_placeholder_and_not_after_the_analysis_date(int year, int? month, int? day, bool withoutAsOf, bool withAsOf)
    {
        var d = new PartialDate(year, month, day);
        Assert.Equal((withoutAsOf, withAsOf), (d.IsRealDate(), d.IsRealDate(new DateOnly(2026, 12, 1))));
    }

    // Born 2000-05-20.
    [Theory]
    [InlineData(2014, null, null, 14)]
    [InlineData(2014, 4, null, 13)]
    [InlineData(2014, 6, null, 14)]
    [InlineData(2014, 6, 1, 14)]
    [InlineData(2014, 5, 21, 14)]
    [InlineData(2014, 5, null, 14)]
    [InlineData(2014, 5, 19, 13)]
    [InlineData(2014, 5, 20, 14)]
    public void Max_age_at_counts_the_birthday_only_when_it_can_have_passed(int y, int? m, int? d, int age) =>
        Assert.Equal(age, D(2000, 5, 20).MaxAgeAt(D(y, m, d)));
}
