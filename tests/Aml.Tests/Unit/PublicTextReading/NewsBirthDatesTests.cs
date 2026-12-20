using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>A birth date as news writes it next to a name (identity-adjudication.md#birth-date-and-gender-stated-in-a-source).</summary>
[Unit(typeof(NewsBirthDates))]
public class NewsBirthDatesTests
{
    [Theory]
    [InlineData("民國69年5月20日生", 1980, 5, 20)]
    [InlineData("69年5月生", 1980, 5, null)]
    [InlineData("69年次", 1980, null, null)]
    [InlineData("1980年5月20日出生", 1980, 5, 20)]
    [InlineData("民國６９年５月２０日生", 1980, 5, 20)]
    [InlineData("80年5月20日生", 1991, 5, 20)]   // a two-digit year without 民國 is a ROC year here
    public void Reads_a_birth_date_as_news_writes_it(string text, int year, int? month, int? day) =>
        Assert.Equal(new PartialDate(year, month, day), NewsBirthDates.Parse(text));

    [Theory]
    [InlineData("69年13月生")]
    [InlineData("69年2月30日生")]
    [InlineData("5年生")]
    [InlineData("٦٩年次")] // digits of another script
    [InlineData("民國69年5月20日")]
    [InlineData("00年1月1日生")]   // ROC year 0 is no year
    [InlineData("00年次")]
    [InlineData("民國0年1月1日生")]
    [InlineData("1980年5月00日生")]   // a 0 day or month in either era
    [InlineData("1980年00月00日生")]
    [InlineData("民國69年5月00日生")]
    public void A_text_that_is_no_birth_date_reads_as_nothing(string text) => Assert.Null(NewsBirthDates.Parse(text));
}
