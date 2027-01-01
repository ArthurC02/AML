using Aml.Core.PublicTextReading.Digest;
using Aml.Core.SharedKernel.Dates;
using static Aml.Tests.NewsDigestInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsDigest))]
public class NewsDigestDateTests
{
    [Theory]
    [InlineData("王大明昨（6）日遭起訴。", "2026-05-06")]
    [InlineData("王大明昨天遭起訴。", "2026-05-06")]
    [InlineData("王大明於3日遭起訴。", "2026-05-03")]
    [InlineData("王大明於12日遭起訴。", "2026-04-12")]
    [InlineData("王大明於12月3日遭起訴。", "2025-12-03")]
    [InlineData("王大明於１１３年５月６日遭起訴。", "2024-05-06")]
    [InlineData("王大明於١١٣年٥月٦日遭起訴。", null)]
    [InlineData("王大明去年遭起訴。", "2025")]
    [InlineData("王大明日前遭起訴。", null)]
    [InlineData("王大明判處有期徒刑3年6月。", null)]
    [InlineData("王大明遭羈押2月。", null)]
    public void A_date_is_resolved_against_the_publication_date(string news, string? date)
    {
        var d = DigestOf(News(news, new PartialDate(2026, 5, 7)));
        Assert.Equal(date, Assert.Single(d.Events).DateValue?.ToString());
    }

    [Theory]
    [InlineData("2030年5月6日", "2031-06-01", "2030-05-06")]
    [InlineData("2030年5月6日", "2028-06-01", null)]
    [InlineData("2030年5月6日", null, "2030-05-06")]
    [InlineData("民國9999年1月1日", null, null)]
    public void Without_a_publication_date_a_written_year_is_bounded_by_the_analysis_date(string written, string? asOf, string? date)
    {
        var d = DigestOf(News($"王大明於{written}遭起訴。"), asOf: asOf is null ? null : DateOnly.Parse(asOf, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(date, Assert.Single(d.Events).DateValue?.ToString());
    }

    [Theory]
    [InlineData(2025, 3, 1, "王大明昨（28）日遭起訴。", "2025-02-28")]
    [InlineData(2025, 3, 1, "王大明於31日遭起訴。", "2025-01-31")]
    [InlineData(2025, 3, 2, "王大明於2月29日遭起訴。", "2024-02-29")]
    [InlineData(2026, 1, 1, "王大明昨天遭起訴。", "2025-12-31")]
    public void A_date_at_a_month_or_year_edge_is_the_latest_that_exists(int year, int month, int day, string news, string date)
    {
        var d = DigestOf(News(news, new PartialDate(year, month, day)));
        Assert.Equal(date, Assert.Single(d.Events).DateValue?.ToString());
    }

    [Theory]
    [InlineData("本院審理王大明詐欺案件，今日宣判，判處王大明有期徒刑一年。", "2026-05-07")]
    [InlineData("臺北地院於5月6日宣判，判決王大明無罪。", "2026-05-06")]
    [InlineData("本案今日宣判，一審曾判處王大明有期徒刑一年。", null)]
    [InlineData("本案今日宣判，合議庭未到，判處王大明有期徒刑一年。", null)]
    [InlineData("本案今日開庭，判處王大明有期徒刑一年。", null)]
    [InlineData("本案今日宣判，檢方起訴王大明。", null)]
    [InlineData("本案今日宣判，判處王大明有期徒刑一年，王大明去年遭起訴。", "2026-05-07")]
    public void A_ruling_takes_the_date_of_the_pronouncement_right_before_it(string news, string? date) =>
        Assert.Equal(date, DigestOf(News(news, new PartialDate(2026, 5, 7))).Events[0].DateValue?.ToString());

    [Fact]
    public void Dated_events_of_one_person_are_told_in_date_order()
    {
        var d = DigestOf(News("王大明於5月6日遭起訴。王大明於3月2日遭羈押。", new PartialDate(2026, 5, 7)));
        Assert.Equal("王大明：2026-03-02 羈押（是否已執行，請核對原文）；2026-05-06 起訴[S2]。", d.Summary[^1]);
    }
}
