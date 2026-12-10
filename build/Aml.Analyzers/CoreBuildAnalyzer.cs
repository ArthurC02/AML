using System.Collections.Immutable;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Aml.Analyzers;

/// <summary>
/// AML0005: Aml.Core takes no package and no framework reference, in its project file or the build files at the root (the
/// only ones that apply to it), builds on the plain SDK, and no Directory.Build file under src/ adds to it (read in Aml.Core
/// and in the projects outside src/).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CoreBuildAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0005";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Core build");
    private static readonly string[] RootBuildFiles = ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"];

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
    }

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        // A build file under src/ that does not import the root one also drops these analyzers there; the test project still reads it.
        if (repo.Project == CoreLayoutAnalyzer.Core || !repo.IsProduct)
            foreach (var (path, file) in repo.Files("src/", "").Where(f => System.IO.Path.GetFileName(f.Path).StartsWith("Directory.Build.", System.StringComparison.Ordinal)))
                context.At(Rule, Location.Create(file.Path, default, default), $"{path}: no build file under src/");
        if (repo.Project != CoreLayoutAnalyzer.Core) return;
        var core = repo.Files(CoreLayoutAnalyzer.Core + "Aml.Core.csproj", "").ToList();
        if (core.Count == 0 || !repo.Files("Directory.Build.props", "").Any())
            throw new RuleDataException(Location.None, "Aml.Core.csproj and Directory.Build.props are read as additional files (Directory.Build.props)");
        foreach (var (path, file) in core.Concat(repo.Files("", "").Where(f => RootBuildFiles.Contains(f.Path))))
        {
            if (file.GetText(context.CancellationToken) is not { } text) continue;
            var document = XDocument.Parse(text.ToString(), LoadOptions.SetLineInfo);
            foreach (var item in document.Descendants().Where(e => e.Name.LocalName is "PackageReference" or "FrameworkReference" or "GlobalPackageReference"))
                context.At(Rule, At(file, text, ((IXmlLineInfo)item).LineNumber), $"{path}: {item.Name.LocalName} {item.Attribute("Include")?.Value}");
            if (path.EndsWith(".csproj", System.StringComparison.Ordinal) && document.Root?.Attribute("Sdk")?.Value != "Microsoft.NET.Sdk")
                context.At(Rule, At(file, text, 1), $"{path}: Aml.Core builds on Microsoft.NET.Sdk alone");
        }
    }

    private static Location At(AdditionalText file, SourceText text, int line) => Report.At(file, text, text.Lines[line - 1].Start);
}
