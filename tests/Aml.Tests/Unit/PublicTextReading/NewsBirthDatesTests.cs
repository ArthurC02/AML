using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsBirthDates))]
public class NewsBirthDatesTests
{
    [Theory]
    [InlineData("民國69年5月20日生", 1980, 5, 20)]
    [InlineData("69年5月生", 1980, 5, null)]
    [InlineData("69年次", 1980, null, null)]
    [InlineData("1980年5月20日出生", 1980, 5, 20)]
    [InlineData("民國６９年５月２０日生", 1980, 5, 20)]
    [InlineData("80年5月20日生", 1991, 5, 20)]
    [InlineData("生于1956年8月", 1956, 8, null)]
    [InlineData("出生於民國45年8月3日", 1956, 8, 3)]
    [InlineData("生于1963年", 1963, null, null)]
    public void Reads_a_birth_date_as_news_writes_it(string text, int year, int? month, int? day) =>
        Assert.Equal(new PartialDate(year, month, day), NewsBirthDates.Parse(text));

    [Theory]
    [InlineData("69年13月生")]
    [InlineData("69年2月30日生")]
    [InlineData("5年生")]
    [InlineData("٦٩年次")]
    [InlineData("民國69年5月20日")]
    [InlineData("00年次")]
    [InlineData("民國0年1月1日生")]
    [InlineData("1980年5月00日生")]
    [InlineData("民國69年00月00日生")]
    public void A_text_that_is_no_birth_date_reads_as_nothing(string text) => Assert.Null(NewsBirthDates.Parse(text));
}
