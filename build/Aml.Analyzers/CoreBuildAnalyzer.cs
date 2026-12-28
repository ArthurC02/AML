using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CoreBuildAnalyzer() : RepositoryAnalyzer("AML0005", "Core build")
{
    private const string CoreProject = "src/Aml.Core/Aml.Core.csproj";
    private static readonly string[] RootBuildFiles = ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"];
    private static readonly string[] References = ["PackageReference", "FrameworkReference", "GlobalPackageReference", "Reference"];

    protected override IEnumerable<Finding> Findings(Repository repo)
    {
        var underSource = repo.IsCore || !repo.IsProduct
            ? repo.Files("src/", "").Where(f => Path.GetFileName(f.Path).StartsWith("Directory.Build.", StringComparison.Ordinal))
                .Select(f => (Location.Create(f.File.Path, default, default), $"{f.Path}: no build file under src/"))
            : [];
        if (!repo.IsCore) return underSource;
        var files = repo.Files("", "").Where(f => f.Path == CoreProject || RootBuildFiles.Contains(f.Path)).ToList();
        if (files.Count(f => f.Path == CoreProject || f.Path == RootBuildFiles[0]) < 2)
            throw new RuleDataException(Location.None, "Aml.Core.csproj and Directory.Build.props are read as additional files (Directory.Build.props)");
        return underSource.Concat(files.SelectMany(f => Taken(repo, f.Path, f.File)));
    }

    private static IEnumerable<Finding> Taken(Repository repo, string path, AdditionalText file)
    {
        var text = file.GetText(repo.Cancellation)!;
        var document = XDocument.Parse(text.ToString(), LoadOptions.SetLineInfo);
        var references = document.Descendants().Where(e => References.Contains(e.Name.LocalName) && !IsLinter(e))
            .Select(e => (Place.OfLine(file, text, ((IXmlLineInfo)e).LineNumber), $"{path}: {e.Name.LocalName} {e.Attribute("Include")?.Value}"));
        return path == CoreProject && document.Root?.Attribute("Sdk")?.Value != "Microsoft.NET.Sdk"
            ? references.Append((Place.OfLine(file, text, 1), $"{path}: Aml.Core builds on Microsoft.NET.Sdk alone"))
            : references;
    }

    private static bool IsLinter(XElement item) => item.Attribute("Include")?.Value == "SonarAnalyzer.CSharp" && item.Attribute("PrivateAssets")?.Value == "all";
}
