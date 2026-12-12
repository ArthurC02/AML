using System.Collections.Immutable;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0020: no build file the analyzed projects read switches the build's rules off (Rules/build-switches.txt). Read in
/// Aml.Core, which is given every project and build file of src/ and tests/ and the root's; RepositoryFilesTests reads the
/// same files from disk, since Aml.Core's own project file could switch off the analyzer that reads it.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class BuildSwitchesAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0020";
    public const string RuleFileName = "build-switches.txt";

    // Spelt in two parts so that this file is not itself a source naming the attribute.
    public const string SuppressionName = "Suppress" + "Message";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Build files keep the rules on");
    private const string SubsetOnly = "only harness/mutate.ps1 chooses a subset build of the tests";
    private static readonly string[] BuildExtensions = [".csproj", ".props", ".targets", ".rsp", ".globalconfig"];
    private static readonly Regex NamedId = new(@"\G(?:Attribute)?\s*\(\s*""[^""]*""\s*,\s*""(?<id>[^""]+)""");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
    }

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        if (!repo.IsCore) return;
        var switches = Switches.Read(repo.Rules(RuleFileName));
        var files = repo.Files("", "").Where(f => IsBuildFile(f.Path)).ToList();
        if (!files.Any(f => f.Path == "Directory.Build.props"))
            throw new RuleDataException(Location.None, "Directory.Build.props is read as an additional file (Directory.Build.props)");
        foreach (var (path, file) in files)
        {
            if (file.GetText(context.CancellationToken) is not { } text) continue;
            foreach (var (line, message) in Find(path, text.ToString(), switches))
                context.At(Rule, Report.At(file, text, text.Lines[line - 1].Start), message);
        }
    }

    public static bool IsBuildFile(string path)
    {
        var name = path.Substring(path.LastIndexOf('/') + 1);
        return !path.StartsWith("tools/", StringComparison.Ordinal)
            && (name.StartsWith("Directory.Build.", StringComparison.Ordinal) || name == ".editorconfig" || BuildExtensions.Any(e => name.EndsWith(e, StringComparison.Ordinal)));
    }

    /// <summary>What in one build file can switch a rule off, each with its line.</summary>
    public static IEnumerable<(int Line, string Message)> Find(string path, string text, Switches switches)
    {
        if (path.EndsWith(".rsp", StringComparison.Ordinal)) return [(1, $"{path}: a response file can set any property: none is read")];
        if (path.EndsWith("config", StringComparison.Ordinal))
            return [.. text.Split('\n').Select((line, i) => (Line: i + 1, Name: switches.Subset.FirstOrDefault(s => line.IndexOf("build_property." + s.Name, StringComparison.OrdinalIgnoreCase) >= 0).Name))
                .Where(f => f.Name is not null).Select(f => (f.Line, $"{path}: names build_property.{f.Name}: {SubsetOnly}"))];
        var found = Suppressions(text).Select(s => (s.Line, $"{path}: names the {SuppressionName} attribute")).ToList();
        XDocument document;
        try { document = XDocument.Parse(text, LoadOptions.SetLineInfo); }
        catch (XmlException e) { return [(1, $"{path}: not read as XML: {e.Message}")]; }
        found.AddRange(document.Descendants().SelectMany(e => Element(path, e, switches).Select(m => (((IXmlLineInfo)e).LineNumber, m))));
        if (path == "Directory.Build.props" && !document.Descendants().Any(e => IsReference(e, switches) && e.Attribute("Include") is not null))
            found.Add((1, $"{path}: no ProjectReference includes {switches.Reference}"));
        return found;
    }

    private static IEnumerable<string> Element(string path, XElement e, Switches switches)
    {
        var name = e.Name.LocalName;
        if (switches.Settings.FirstOrDefault(s => name == s || e.Attributes().Any(a => a.Value.Contains(s)) || (!e.HasElements && e.Value.Contains(s))) is { } setting)
            yield return $"{path}: {setting} can switch the analyzers off";
        foreach (var (subset, _) in switches.Subset.Where(s => s.File != path && (string.Equals(name, s.Name, StringComparison.OrdinalIgnoreCase)
                     || e.Attributes().Any(a => Regex.IsMatch(a.Value, $@"(?<!\w){s.Name}\s*=", RegexOptions.IgnoreCase)))))
            yield return $"{path}: sets {subset}: {SubsetOnly}";
        if (name == "TreatWarningsAsErrors" && !string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase))
            yield return $"{path}: TreatWarningsAsErrors is {e.Value.Trim()}";
        if (switches.Quiet.Contains(name) && switches.Ids.FirstOrDefault(id => e.Value.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0) is { } quieted)
            yield return $"{path}: {name} names {quieted}";
        if (name == "Analyzer" && (e.Attribute("Remove") ?? e.Attribute("Update")) is { } change)
            yield return $"{path}: an Analyzer item {change.Name} changes the analyzers a project runs";
        if (!IsReference(e, switches)) yield break;
        if (e.Attribute("Include") is null)
            yield return $"{path}: the analyzers' reference is removed or changed";
        else if (e.Attribute("Condition") is not null || e.Ancestors().Any(a => a.Name.LocalName is not ("ItemGroup" or "Project")
                     || (a.Attribute("Condition") is { } c && c.Value.Trim() != switches.Condition)))
            yield return $"{path}: the analyzers' reference stands under another condition than {RuleFileName}'s, or in a target";
    }

    private static bool IsReference(XElement e, Switches switches) =>
        e.Name.LocalName == "ProjectReference" && e.Attributes().Any(a => a.Value.IndexOf(switches.ReferenceName, StringComparison.OrdinalIgnoreCase) >= 0);

    /// <summary>Each place a text names the suppression attribute (an alias's declaration too), and the diagnostic it names right after, if any.</summary>
    public static IEnumerable<(int Line, string? Id)> Suppressions(string text)
    {
        for (var at = text.IndexOf(SuppressionName, StringComparison.Ordinal); at >= 0; at = text.IndexOf(SuppressionName, at + 1, StringComparison.Ordinal))
        {
            var id = NamedId.Match(text, at + SuppressionName.Length);
            yield return (text.Take(at).Count(c => c == '\n') + 1, id.Success ? id.Groups["id"].Value : null);
        }
    }
}

/// <summary>Rules/build-switches.txt read: the analyzers' reference and its one condition, the settings, the warning switches and the ids they may not name, the allowed suppressions.</summary>
public sealed class Switches
{
    private Switches(RuleFile rules)
    {
        rules.OnlyKeys("reference", "condition", "setting", "quiet", "id", "attribute", "subset");
        Subset = [.. rules.Keyed("subset").Select(s => (s.Row.Fields[1], s.Row.Fields.Length > 2 ? s.Row.Fields[2] : null))];
        Reference = rules.One("reference").Value;
        Condition = rules.One("condition").Value;
        Settings = [.. rules.Values("setting")];
        Quiet = [.. rules.Values("quiet")];
        Ids = [.. rules.Values("id")];
        Attributes = [.. rules.Keyed("attribute").Select(a => a.Row.Fields is { Length: >= 4 } f ? (a.Row, f[1], f[2])
            : throw rules.Error(rules.At(a.Row), $"expected \"attribute <file> <id> <reason>\": {a.Row.Text}"))];
    }

    public string Reference { get; }
    public string ReferenceName => Reference.Substring(Reference.LastIndexOf('/') + 1);
    public string Condition { get; }
    public IReadOnlyList<string> Settings { get; }
    public IReadOnlyList<string> Quiet { get; }
    public IReadOnlyList<string> Ids { get; }
    public IReadOnlyList<(RuleRow Row, string Path, string Id)> Attributes { get; }

    /// <summary>The subset build's properties, each with the one build file that may set it, if any.</summary>
    public IReadOnlyList<(string Name, string? File)> Subset { get; }

    public static Switches Read(RuleFile rules) => new(rules);
}
