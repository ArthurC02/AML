using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(CoreAmbientAnalyzer))]
public class CoreAmbientAnalyzerTests
{
    private const string Rules = "build/Aml.Analyzers/Rules/core-ambient-uses.txt";

    [Theory]
    [InlineData("System.IO", "record R(string Path, string File);", false)]
    [InlineData("System.IO", "var n = r.Path.Length + r.File.Trim().Length + File.Length;", false)]
    [InlineData("System.IO", "enum Source { File, Stream, Path }", false)]
    [InlineData("System.IO", "var s = Source.Stream;", false)]
    [InlineData("System.IO", "var x = Path.GetFileName(name);", true)]
    [InlineData("System.IO", "var x = System.IO.Path.GetFileName(name);", true)]
    [InlineData("System.IO", "var t = File.ReadAllText(p);", true)]
    [InlineData("System.IO", "using var reader = new StreamReader(stream);", true)]
    [InlineData("System.IO", "static string Read(Stream stream) => \"\";", true)]
    [InlineData("System.IO", "var s = $\"name {Path.GetFileName(p)}\";", true)]
    [InlineData("System.IO", "var s = \"Path.GetFileName(p)\";", false)]
    [InlineData("System.Net", "record Host(string IPAddress);", false)]
    [InlineData("System.Net", "var ok = IPAddress.TryParse(h, out _);", true)]
    [InlineData("System.Net", "var ok = System.Net.IPAddress.TryParse(h, out _);", true)]
    [InlineData("Environment.", "var e = ctx.Environment.Name;", false)]
    [InlineData("Environment.", "record Run(string Environment);", false)]
    [InlineData("Environment.", "var v = Environment.GetEnvironmentVariable(\"X\");", true)]
    [InlineData("Console.", "var c = ui.Console.Width;", false)]
    [InlineData("Console.", "Console.WriteLine(x);", true)]
    [InlineData("Random", "enum Pick { First, Random } var p = Pick.Random;", false)]
    [InlineData("Random", "record Draw(bool Random);", false)]
    [InlineData("Random", "var r = new Random(1);", true)]
    [InlineData("Random", "var n = Random.Shared.Next();", true)]
    [InlineData("Random", "private readonly Random rng = new();", true)]
    [InlineData("RandomNumberGenerator", "var b = RandomNumberGenerator.GetBytes(4);", true)]
    [InlineData("Stopwatch", "record Timing(TimeSpan Stopwatch);", false)]
    [InlineData("Stopwatch", "var s = Stopwatch.StartNew();", true)]
    [InlineData("DateTime.UtcNow", "record R(DateTime UtcNow);", false)]
    [InlineData("DateTime.UtcNow", "var d = DateTime.UtcNow;", true)]
    [InlineData("DateTime.UtcNow", "var s = $\"at {DateTime.UtcNow:O}\";", true)]
    [InlineData("DateTime.UtcNow", "var s = \"DateTime.UtcNow\"; // DateTime.UtcNow", false)]
    [InlineData("DateTime.Today", "var d = System.DateTime.Today;", true)]
    [InlineData("TimeProvider.System", "var t = TimeProvider.System.GetUtcNow();", true)]
    [InlineData("Guid.CreateVersion7", "var g = Guid.CreateVersion7();", true)]
    [InlineData("Task.Delay", "await Task.Delay(10);", true)]
    [InlineData("Thread.Sleep", "Thread.Sleep(10);", true)]
    [InlineData("System.Text.Json", "record R(string Json); var s = p.ToJson();", false)]
    [InlineData("System.Text.Json", "using System.Text.Json;", true)]
    [InlineData("System.Text.Json", "[JsonIgnore] public int X { get; init; }", true)]
    [InlineData("System.Text.Json", "var s = JsonSerializer.Serialize(x);", true)]
    public void A_pattern_matches_uses_not_identifiers(string name, string code, bool use) =>
        Assert.Equal(use, CoreAmbientAnalyzer.Patterns[name].IsMatch(CSharpText.MaskKeepingHoles(code)));

    private const string X = "src/Aml.Core/Shared/X.cs";
    private static string NotListed(string line, string use) => $"AML0009 {X}:{line}: {X}: System.Text.Json {use}, not listed in core-ambient-uses.txt";
    private const string NotUsed = $"AML0009 {Rules}:2: {X}: System.Text.Json JsonIgnore, listed but not used: remove its row";

    [Theory]
    [InlineData("[JsonIgnore] int A;\n[JsonIgnore] int B;", "")]
    [InlineData("[JsonIgnore] int A;\n[JsonIgnore] int B;\n[JsonIgnore] int C;", "3 JsonIgnore")]
    [InlineData("[JsonIgnore] int A;\nvar s = JsonSerializer.Serialize(A);", "2 JsonSerializer|not used")]
    [InlineData("[JsonIgnore] int A;", "not used")]
    public async Task The_ratchet_holds_each_listed_file_to_its_listed_uses(string code, string expected)
    {
        const string allowed = $"System.Text.Json {X} JsonIgnore\nSystem.Text.Json {X} JsonIgnore\n";
        var lines = expected.Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e == "not used" ? NotUsed : NotListed(e.Split(' ')[0], e.Split(' ')[1]));

        Assert.Equal(lines.Order(StringComparer.Ordinal),
            await AnalyzerRun.Diagnostics(new CoreAmbientAnalyzer(), "src/Aml.Core/", [(X, code), ("src/Aml.Core/Shared/Y.cs", "int B;")], [(Rules, allowed)]));
    }

    [Fact]
    public async Task The_ratchet_fails_a_use_in_a_file_not_listed() =>
        Assert.Equal(["AML0009 src/Aml.Core/Shared/Y.cs:1: src/Aml.Core/Shared/Y.cs: System.Text.Json System.Text.Json.Serialization.JsonIgnore, not listed in core-ambient-uses.txt"],
            await AnalyzerRun.Diagnostics(new CoreAmbientAnalyzer(), "src/Aml.Core/",
                [(X, "[JsonIgnore] int A;"), ("src/Aml.Core/Shared/Y.cs", "[System . Text.Json.Serialization.JsonIgnore] int A;")],
                [(Rules, $"System.Text.Json {X} JsonIgnore")]));
}
