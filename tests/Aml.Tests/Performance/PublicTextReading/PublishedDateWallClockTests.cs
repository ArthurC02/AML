using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.PublicTextReading.Web.Html;
using Aml.Infra.SharedKernel.Html;

namespace Aml.Tests.Performance.PublicTextReading;

[Collection("Wall-clock bounded tests")]
[Performance(typeof(PublishedDates), typeof(MainText))]
public class PublishedDateWallClockTests
{
    private const string Article =
        "臺北地檢署偵結一起詐欺案，被告王姓男子涉嫌以投資名義吸收資金，金額達新臺幣三千萬元，依詐欺及洗錢罪嫌提起公訴。"
        + "檢察官調查發現，被告陸續向數十名投資人招攬，並將款項轉入人頭帳戶，再層轉至境外。";

    [Theory]
    // A label inside 200 nested elements is read; a page nesting deeper than NestingDepth.Max is refused for its depth
    // (a FormatException, not the parse budget's), with a thousand labels on it. Either within a bound of processor time.
    [InlineData(200, "2026-11-20")]
    [InlineData(5_000, null)]
    public void A_page_nested_past_the_limit_is_refused_by_its_depth_and_one_within_it_read_within_a_processor_time_bound(int depth, string? on)
    {
        var html = "<html><body>" + string.Concat(Enumerable.Repeat("<div>", depth)) + "<span>發布日期：115-11-20</span>"
            + string.Concat(Enumerable.Repeat("<span>發布日期：115-11-20</span>", 1_000)) + $"<p>{Article}</p></body></html>";
        var started = ThreadTime.Now;

        if (on is null) Assert.Throws<FormatException>(() => MainText.FromHtml(html)); // the exact type: not HtmlParse.ParseBudgetException
        else Assert.Equal(on, MainText.FromHtml(html).PublishedOn?.ToString());
        var took = ThreadTime.Now - started;
        Assert.True(took < TimeSpan.FromSeconds(5), $"took {took} of processor time");
    }

    [Fact]
    public void A_long_line_opening_a_bracket_it_never_closes_is_read_quickly_and_states_no_date()
    {
        // 1 MB of dates after an opening bracket: unbounded, the dateline pattern backtracked for seconds.
        var line = "[" + string.Concat(Enumerable.Repeat("2026-1-1 ", 1_000_000 / 9));
        var started = ThreadTime.Now;

        var text = PublishedDates.FromText(line + "\n" + line + "\n" + line);
        var meta = MainText.FromHtml($"<html><head><script type='application/ld+json'>{line}</script></head><body><article><p>{Article}</p></article></body></html>");

        var took = ThreadTime.Now - started;
        Assert.Equal((0, (PartialDate?)null, PublicationSource.Missing), (text!.Count, meta.PublishedOn, meta.PublishedOnSource));
        Assert.True(took < TimeSpan.FromSeconds(5), $"took {took} of processor time");
    }
}
