using Aml.Infra.SharedKernel.Html;

namespace Aml.Tests.Performance.SharedKernel;

[Collection("Wall-clock bounded tests")]
[Performance(typeof(HtmlExport), typeof(HtmlParse))]
public class CaseReaderWallClockTests
{
    private static string Nested(int depth, string open) => string.Concat(Enumerable.Repeat(open, depth)) + "<table><tr><td>a</td><td>b</td></tr></table>";

    [Fact]
    public void Html_of_a_million_elements_is_refused_at_the_parse_budget() =>
        Parallel.ForEach(new Func<string>[]
        {
            () => HtmlExport.ToExportText(Nested(1_000_000, "<div>"), HtmlExport.Plain),
            () => HtmlExport.ToExportText(Nested(1_000_000, "<span-a></span>"), HtmlExport.Plain),
        }, read =>
        {
            var started = ThreadTime.Now;
            Assert.Throws<HtmlParse.ParseBudgetException>(read);
            var took = ThreadTime.Now - started;
            Assert.True(took >= HtmlParse.ParseBudget && took < HtmlParse.ParseBudget + TimeSpan.FromSeconds(1), $"took {took} of processor time");
        });

    [Fact]
    public void Forty_thousand_labels_are_read_within_ten_seconds()
    {
        var read = ThreadTime.Now;
        HtmlExport.ToExportText(string.Concat(Enumerable.Repeat("<label for=z>a</label>", 40_000)), HtmlExport.Plain);
        var readIn = ThreadTime.Now - read;
        Assert.True(readIn < TimeSpan.FromSeconds(10), $"read in {readIn} of processor time");
    }
}
