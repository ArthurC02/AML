using Aml.Infra.SharedKernel.Html;

namespace Aml.Tests.Performance.SharedKernel;

[Collection("Wall-clock bounded tests")]
[Performance(typeof(HtmlExport), typeof(HtmlParse), typeof(NestingDepth), typeof(TableGrid))]
public class CaseReaderWallClockTests
{
    private static string Nested(int depth, string open = "<div>") => string.Concat(Enumerable.Repeat(open, depth)) + "<table><tr><td>a</td><td>b</td></tr></table>";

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
    public void Html_nested_too_deep_is_refused_and_unclosed_elements_within_the_limit_are_read()
    {
        Assert.Throws<FormatException>(() => HtmlExport.ToExportText(Nested(NestingDepth.Max + 10), HtmlExport.Plain));
        Assert.Throws<FormatException>(() => HtmlExport.ToExportText(string.Concat(Enumerable.Repeat("<table><tr><td>", 100)), HtmlExport.Plain));
        Assert.Equal(["a", "b", ""], HtmlExport.ToExportText(Nested(NestingDepth.Max - 10), HtmlExport.Plain).Split('\n'));
        Assert.Equal(["x", ""], HtmlExport.ToExportText(string.Concat(Enumerable.Repeat("<p><br>", 10_000)) + "x", HtmlExport.Plain).Split('\n'));
        Assert.Equal(["h", ""], HtmlExport.ToExportText(string.Concat(Enumerable.Repeat("<div>", 250)) + string.Concat(Enumerable.Repeat("<p>", 1_000)) + "<h1>h</h1>", HtmlExport.Plain).Split('\n'));
    }

    [Fact]
    public void Cells_spreading_into_too_much_text_or_too_many_cells_are_refused()
    {
        Assert.Throws<FormatException>(() => HtmlExport.ToExportText($"<table><tr><td colspan=\"1000\">{new string('x', 100_000)}</td></tr></table>", HtmlExport.Plain));
        var table = $"<table><tr><td colspan=\"100\">{new string('x', 100_000)}</td></tr></table>";
        Assert.Equal(2, HtmlExport.ToExportText(table, HtmlExport.Plain).Split('\n').Length);
        Assert.Throws<FormatException>(() => HtmlExport.ToExportText(string.Concat(Enumerable.Repeat(table, 3)), HtmlExport.Plain));
        var spread = "<table><tr><td rowspan=\"65534\" colspan=\"1000\">x</td></tr>" + string.Concat(Enumerable.Repeat("<tr><td>y</td></tr>", 1_000)) + "</table>";
        Assert.Throws<FormatException>(() => HtmlExport.ToExportText(spread, HtmlExport.Plain));
    }

    [Fact]
    public void Forty_thousand_labels_are_read_within_ten_seconds()
    {
        var read = ThreadTime.Now;
        HtmlExport.ToExportText(string.Concat(Enumerable.Repeat("<label for=z>a</label>", 40_000)), HtmlExport.Plain);
        var readIn = ThreadTime.Now - read;
        Assert.True(readIn < TimeSpan.FromSeconds(10), $"read in {readIn} of processor time");
    }

    [Fact]
    public void The_label_of_a_checked_choice_is_read()
    {
        Assert.Contains("v7", HtmlExport.ToExportText("<input type=radio name=a id=x checked><label for=x>v7</label><label for=x>v8</label>", HtmlExport.Plain), StringComparison.Ordinal);
        Assert.Contains("v9", HtmlExport.ToExportText("<label><input type=radio name=b checked>v9</label>", HtmlExport.Plain), StringComparison.Ordinal);
    }
}
