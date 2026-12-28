using System.Diagnostics.CodeAnalysis;
using Aml.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Aml.Tests.Architecture.Build;

internal static class AnalyzerRun
{
    private const string Root = "/repo/";
    private static readonly Lazy<MetadataReference> CoreLibrary = new(() => MetadataReference.CreateFromFile(typeof(object).Assembly.Location));

    public static async Task<string[]> Diagnostics(DiagnosticAnalyzer analyzer, string project, (string Path, string Text)[] sources,
        (string Path, string Text)[] files, bool wired = true, string? subset = null)
    {
        var ct = TestContext.Current.CancellationToken;
        var trees = sources.Select(s => CSharpSyntaxTree.ParseText(s.Text, path: Root + s.Path, cancellationToken: ct));
        var on = analyzer.SupportedDiagnostics.ToDictionary(d => d.Id, _ => ReportDiagnostic.Error);
        var compilation = CSharpCompilation.Create("Sample", trees, [CoreLibrary.Value], new CSharpCompilationOptions(OutputKind.ConsoleApplication, specificDiagnosticOptions: on));
        var options = new AnalyzerOptions([.. files.Select(f => new Text(Root + f.Path, f.Text))], new Options(wired ? project : null, subset));
        var diagnostics = await compilation.WithAnalyzers([analyzer], options).GetAnalyzerDiagnosticsAsync(ct);
        return [.. diagnostics.Select(Format).Order(StringComparer.Ordinal)];
    }

    private static string Format(Diagnostic d)
    {
        var span = d.Location.GetLineSpan();
        var path = span.Path?.StartsWith(Root, StringComparison.Ordinal) == true ? span.Path[Root.Length..] : span.Path ?? "";
        return $"{d.Id} {path}:{span.StartLinePosition.Line + 1}: {d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}";
    }

    private sealed class Text(string path, string text) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private sealed class Options(string? project, string? subset) : AnalyzerConfigOptionsProvider
    {
        private readonly Values _values = new(new Dictionary<string, string?>
        {
            ["build_property.AmlRepositoryRoot"] = project is null ? null : Root,
            ["build_property.ProjectDir"] = project is null ? null : Root + project,
            [Repository.TestSubsetProperty] = subset,
        });

        public override AnalyzerConfigOptions GlobalOptions => _values;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _values;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _values;
    }

    private sealed class Values(Dictionary<string, string?> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) =>
            (value = values.GetValueOrDefault(key)) is not null;
    }
}
