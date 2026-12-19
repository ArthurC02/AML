using Aml.Core.Cases;
using Aml.Core.Cases.Codes;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// Every code the Golden Cases emit is in the catalog, and every entry points at an existing doc section.
/// </summary>
[Integration(typeof(CodeCatalog))]
public class CodeCatalogFileTests
{
    internal static void AssertKnown(CaseInput input, CaseAnalysis a)
    {
        var missing = EmittedCodes.Of(input, a).Where(c => CodeCatalog.Entries(c).Count == 0).ToList();
        Assert.True(missing.Count == 0, "Not in CodeCatalog: " + string.Join(", ", missing));
    }

    [Theory]
    [InlineData("GC-01")]
    [InlineData("GC-02")]
    [InlineData("GC-03")]
    [InlineData("GC-11")]
    [InlineData("GC-12")]
    public void Golden_case_codes_are_in_the_catalog(string gc)
    {
        var input = TxtCaseReader.Read(GoldenCaseFiles.Folder(gc));
        AssertKnown(input, CaseAnalyzer.Analyze(input, TestDates.AsOf));
    }

    [Fact]
    public void Every_entry_points_at_an_existing_doc_section()
    {
        var root = Path.GetFullPath(Path.Combine(GoldenCaseFiles.Folder("GC-01"), "..", "..", ".."));
        // GitHub heading anchors: lower case, punctuation dropped, spaces to hyphens.
        static string Slug(string heading) => string.Concat(heading.Trim().ToLowerInvariant()
            .Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')).Replace(' ', '-');
        Assert.All(CodeCatalog.All.Values.Select(e => e.Doc).Distinct(), doc =>
        {
            var (file, anchor) = (doc.Split('#')[0], doc.Split('#')[1]);
            var headings = File.ReadLines(Path.Combine(root, file)).Where(l => l.StartsWith('#')).Select(l => Slug(l.TrimStart('#')));
            Assert.Contains(anchor, headings);
        });
    }
}
