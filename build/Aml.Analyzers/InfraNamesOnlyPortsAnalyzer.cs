using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class InfraNamesOnlyPortsAnalyzer() : RepositoryAnalyzer("AML0007", "Infra names only the storage ports")
{
    private static readonly Regex Name = new(@"(?<![\w.@])(?:(?:global\s*::\s*)?@?Aml\s*\.\s*)?@?Services\b(?!\s*\.\s*@?Ports\b)(?=\s*[.;])");

    protected override IEnumerable<Finding> Findings(Repository repo) =>
        from file in repo.Sources("src/Aml.Infra/")
        from m in Name.All(CSharpText.MaskKeepingHoles(repo.Text(file.Tree)))
        select (Place.Of(file.Tree, m.Index), $"{file.Path}: {m.Value}");
}
