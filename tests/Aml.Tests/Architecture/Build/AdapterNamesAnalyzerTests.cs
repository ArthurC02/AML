using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(AdapterNamesAnalyzer))]
public class AdapterNamesAnalyzerTests
{
    private const string Rules = "build/Aml.Analyzers/Rules/adapter-names.txt";
    private const string Data = """
        composition src/Aml.Api/Program.cs
        gemini src/Aml.Infra/Search/Gemini/
        sqlite src/Aml.Infra/*/Persistence/
        """;

    private static readonly (string, string)[] Projects =
        [("src/Aml.Core/Aml.Core.csproj", "<Project />"), ("src/Aml.Infra/Aml.Infra.csproj", "<Project />"), ("src/Aml.Api/Aml.Api.csproj", "<Project />"), (Rules, Data)];

    [Theory]
    [InlineData("var db = new SqliteDatabase();", "sqlite", 1)]
    [InlineData("using Microsoft.Data.Sqlite;", "sqlite", 1)]
    [InlineData("// the ONNX models", "onnx", 1)]
    [InlineData("var m = ONNXModel.Load();", "onnx", 1)]
    [InlineData("var m = MyOnnx2;", "onnx", 1)]
    [InlineData("var k = \"Search:Gemini:ApiKey\";", "gemini", 1)]
    [InlineData("using AngleSharp.Dom;", "anglesharp", 1)]
    [InlineData("class OpenXmlNamespaces { }", "openxml", 1)]
    [InlineData("// excellent, excel and Excel's", "excel", 2)]
    [InlineData("var b = Bonnx + onnxes;", "onnx", 0)]
    [InlineData("var h = \"googleapis.com\";", "google", 0)]
    [InlineData("class PlatformCall { }", "onnx", 0)]
    public void A_name_is_found_where_it_starts_and_ends_an_identifier_part(string text, string name, int expected) =>
        Assert.Equal(expected, AdapterNamesAnalyzer.Find(text, name).Count());

    [Fact]
    public async Task A_name_outside_its_adapter_fails_in_code_in_a_string_and_in_a_comment()
    {
        (string, string)[] sources =
        [
            ("src/Aml.Core/Search/Provider.cs", "class GeminiProvider\n{\n    string K = \"Search:Gemini:Model\";\n    // the Gemini provider\n    string R = \"Redis\";\n}"),
            ("src/Aml.Core/Search/Words.cs", "class Words { string W = \"Platform, excellent, Bonnx\"; }"),
        ];

        Assert.Equal(
            [
                "AML0022 src/Aml.Core/Search/Provider.cs:1: src/Aml.Core/Search/Provider.cs: gemini is named outside its adapter: adapter-names.txt lists where it may be",
                "AML0022 src/Aml.Core/Search/Provider.cs:3: src/Aml.Core/Search/Provider.cs: gemini is named outside its adapter: adapter-names.txt lists where it may be",
                "AML0022 src/Aml.Core/Search/Provider.cs:4: src/Aml.Core/Search/Provider.cs: gemini is named outside its adapter: adapter-names.txt lists where it may be",
            ],
            await AnalyzerRun.Diagnostics(new AdapterNamesAnalyzer(), "src/Aml.Core/", sources, Projects));
    }

    [Fact]
    public async Task A_name_passes_in_its_adapter_and_fails_in_another_adapter() =>
        Assert.Equal(
            ["AML0022 src/Aml.Infra/Search/Platform/Client.cs:1: src/Aml.Infra/Search/Platform/Client.cs: gemini is named outside its adapter: adapter-names.txt lists where it may be"],
            await AnalyzerRun.Diagnostics(new AdapterNamesAnalyzer(), "src/Aml.Infra/",
            [
                ("src/Aml.Infra/Search/Gemini/GeminiWebSearch.cs", "class GeminiWebSearch { string K = \"Search:Gemini:ApiKey\"; }"),
                ("src/Aml.Infra/Search/Persistence/SearchStore.cs", "using Microsoft.Data.Sqlite; class SearchStore { }"),
                ("src/Aml.Infra/Search/Platform/Client.cs", "class Client { } // as the Gemini provider answers"),
            ], Projects));

    [Fact]
    public async Task Every_name_passes_in_a_composition_file() =>
        Assert.Empty(await AnalyzerRun.Diagnostics(new AdapterNamesAnalyzer(), "src/Aml.Api/",
            [("src/Aml.Api/Program.cs", "class P { object G = new GeminiWebSearch(); object S = new SqliteDatabase(); }")], Projects));

    [Theory]
    [InlineData("gemini", "expected \"composition <path>…\" or \"<name in lower case> <path>…\": gemini")]
    [InlineData("Gemini src/Aml.Core/", "expected \"composition <path>…\" or \"<name in lower case> <path>…\": Gemini src/Aml.Core/")]
    [InlineData("gemini Aml.Core/", "Aml.Core/: a path is under src/, a folder ending in /, * one whole segment: gemini Aml.Core/")]
    [InlineData("gemini src/Aml.Core/\ngemini src/Aml.Infra/", "a second row for gemini")]
    public async Task A_garbled_row_fails_at_its_line(string data, string message) =>
        Assert.Equal([$"AML0022 {Rules}:{data.Split('\n').Length}: adapter-names.txt: {message}"],
            await AnalyzerRun.Diagnostics(new AdapterNamesAnalyzer(), "src/Aml.Core/", [("src/Aml.Core/A.cs", "class A { }")], [(Rules, data)]));
}
