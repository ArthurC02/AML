using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WiringAnalyzer() : RepositoryAnalyzer("AML0019", "Analyzer wiring")
{
    protected override IEnumerable<Finding> Unwired =>
        [(Location.None, "build_property.AmlRepositoryRoot and build_property.ProjectDir are required, the project under the root (Directory.Build.props): without them no AML rule runs")];

    protected override IEnumerable<Finding> Findings(Repository repo) => [];
}
