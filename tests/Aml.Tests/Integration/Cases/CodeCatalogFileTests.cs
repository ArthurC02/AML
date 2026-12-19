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

    // Every enum value the bank's and the platform's published contracts name is a catalogued code, each array under the
    // kind of the enum type whose values it holds (HIT and UNKNOWN are the condition status's one entry).
    [Fact]
    public void Every_enum_value_of_the_published_contract_is_a_catalogued_code()
    {
        var host = Path.Combine(GoldenCaseFiles.Folder("GC-01"), "..", "..", "..", "tests", "Aml.Tests", "E2E", "Host");
        string[] contracts = ["Contracts", "PlatformContract"];
        var arrays = contracts.SelectMany(c => Directory.GetFiles(Path.Combine(host, c), "*.json", SearchOption.AllDirectories))
            .SelectMany(f => EnumArrays(System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(f))))
            .Select(a => a.OfType<string>().Order(StringComparer.Ordinal).ToList())
            .Where(a => a.Count > 0).ToList();
        // Core's namespace order keeps these types out of EnumKinds; their entries are by kind only.
        var byKind = CodeCatalog.EnumKinds.Concat(new Dictionary<Type, string>
        {
            [typeof(CaseStatus)] = "CASE_STATUS",
            [typeof(PairChangeKind)] = "PAIR_CHANGE",
            [typeof(Aml.Services.Ports.JobStatus)] = "JOB_STATUS",
        });
        var kinds = byKind.ToDictionary(
            x => string.Join(",", Enum.GetValues(x.Key).Cast<Enum>().Select(v => System.Text.Json.JsonSerializer.Serialize(v, x.Key, AmlJson.Options).Trim('"')).Order(StringComparer.Ordinal)),
            x => x.Value);
        var missing = arrays.SelectMany(a => a.Select(code => kinds.TryGetValue(string.Join(",", a), out var kind)
                ? CodeCatalog.Find(kind, code) is not null || (code is "HIT" or "UNKNOWN" && CodeCatalog.Find("CONDITION_STATUS", code) is not null) ? null : $"{kind}:{code}"
                : $"no kind for [{string.Join(",", a)}]"))
            .OfType<string>().Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0, "Not in CodeCatalog: " + string.Join("; ", missing));
    }

    private static IEnumerable<List<string?>> EnumArrays(System.Text.Json.Nodes.JsonNode? node) => node switch
    {
        System.Text.Json.Nodes.JsonObject o => o.SelectMany(p => p.Key == "enum" && p.Value is System.Text.Json.Nodes.JsonArray a
            ? [[.. a.Select(v => v is System.Text.Json.Nodes.JsonValue j && j.TryGetValue<string>(out var s) ? s : null)]]
            : EnumArrays(p.Value)),
        System.Text.Json.Nodes.JsonArray a => a.SelectMany(EnumArrays),
        _ => [],
    };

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
