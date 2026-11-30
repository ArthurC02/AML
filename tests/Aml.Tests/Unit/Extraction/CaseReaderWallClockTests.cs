using Aml.Infra.Html;

namespace Aml.Tests.Unit.Extraction;

[Collection("Wall-clock bounded tests")]
public class CaseReaderWallClockTests
{
    [Fact]
    public void Html_too_deep_or_spreading_into_too_many_cells_is_refused_not_read()
    {
        // 100,000 nested divs would overflow the stack of a recursive read, which no catch survives, and take the parser
        // minutes. The parse is cut at its budget, as text or as bytes, whatever markup does the nesting.
        static string Nested(int depth, string open = "<div>") => string.Concat(Enumerable.Repeat(open, depth)) + "<table><tr><td>a</td><td>b</td></tr></table>";
        var started = System.Diagnostics.Stopwatch.StartNew();
        Parallel.ForEach(new Func<string>[]
        {
            () => HtmlExport.ToExportText(Nested(200_000, "<div>"), HtmlExport.Kind.Customer),
            () => HtmlExport.ToExportText(Nested(200_000, "<div/>"), HtmlExport.Kind.Customer),
            () => HtmlExport.ToExportText(Nested(200_000, "<rt>"), HtmlExport.Kind.Customer),
            () => HtmlExport.ToExportText(Nested(200_000, "<span-a></span>"), HtmlExport.Kind.Customer),
            () => HtmlExport.ToExportText(Nested(200_000, "<p><div>"), HtmlExport.Kind.Customer),
        }, read => Assert.Throws<FormatException>(read));
        // One parse per core: on one core the five parses can use five budgets in sequence.
        Assert.True(started.Elapsed < HtmlExport.ParseBudget * (Environment.ProcessorCount >= 5 ? 4 : 8), $"took {started.Elapsed}");
        Assert.Throws<FormatException>(() => HtmlExport.ToExportText(Nested(HtmlExport.MaxDepth + 10), HtmlExport.Kind.Customer));
        Assert.Throws<FormatException>(() => HtmlExport.ToExportText(string.Concat(Enumerable.Repeat("<table><tr><td>", 100)), HtmlExport.Kind.Customer));
        Assert.Equal(["a", "b", ""], HtmlExport.ToExportText(Nested(HtmlExport.MaxDepth - 10), HtmlExport.Kind.Customer).Split('\n'));
        Assert.Equal(["x", ""], HtmlExport.ToExportText(string.Concat(Enumerable.Repeat("<p><br>", 10_000)) + "x", HtmlExport.Kind.Customer).Split('\n'));
        Assert.Throws<FormatException>(() => HtmlExport.ToExportText($"<table><tr><td colspan=\"1000\">{new string('x', 100_000)}</td></tr></table>", HtmlExport.Kind.CaseTable));
        var table = $"<table><tr><td colspan=\"100\">{new string('x', 100_000)}</td></tr></table>";
        Assert.Equal(2, HtmlExport.ToExportText(table, HtmlExport.Kind.CaseTable).Split('\n').Length);
        Assert.Throws<FormatException>(() => HtmlExport.ToExportText(string.Concat(Enumerable.Repeat(table, 3)), HtmlExport.Kind.CaseTable));

        // 40,000 labels took 61 s before linear reading.
        var read = System.Diagnostics.Stopwatch.StartNew();
        HtmlExport.ToExportText(string.Concat(Enumerable.Repeat("<label for=z>a</label>", 40_000)), HtmlExport.Kind.Customer);
        Assert.True(read.Elapsed < TimeSpan.FromSeconds(10), $"read in {read.Elapsed}");
        Assert.Equal(["h", ""], HtmlExport.ToExportText(string.Concat(Enumerable.Repeat("<div>", 250)) + string.Concat(Enumerable.Repeat("<p>", 1_000)) + "<h1>h</h1>", HtmlExport.Kind.Customer).Split('\n'));
        Assert.Contains("v7", HtmlExport.ToExportText("<input type=radio name=a id=x checked><label for=x>v7</label><label for=x>v8</label>", HtmlExport.Kind.Customer), StringComparison.Ordinal);
        Assert.Contains("v9", HtmlExport.ToExportText("<label><input type=radio name=b checked>v9</label>", HtmlExport.Kind.Customer), StringComparison.Ordinal);

        var spread = "<table><tr><td rowspan=\"65534\" colspan=\"1000\">x</td></tr>" + string.Concat(Enumerable.Repeat("<tr><td>y</td></tr>", 1_000)) + "</table>";
        Assert.Throws<FormatException>(() => HtmlExport.ToExportText(spread, HtmlExport.Kind.CaseTable));
    }
}
