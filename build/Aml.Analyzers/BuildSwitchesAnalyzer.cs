using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class BuildSwitchesAnalyzer() : RepositoryAnalyzer("AML0020", "Build files keep the rules on")
{
    public const string RuleFileName = "build-switches.txt";
    public const string SuppressionName = "Suppress" + "Message";
    private const string SubsetOnly = "only harness/mutate.ps1 chooses a subset build of the tests";
    private const string RootConfig = ".editorconfig";
    private static readonly string[] BuildExtensions = [".csproj", ".props", ".targets", ".rsp", ".globalconfig"];
    private static readonly Regex OwnRoot = new(@"^\s*root\s*[=:]\s*true\s*([#;].*)?$", RegexOptions.IgnoreCase);
    private static readonly Regex SectionOrSeverity = new(
        @"^\s*(?:\[(?<section>(?:[^#;]|\\#|\\;)+)\]|dotnet_diagnostic\.(?<id>[\w.\-]+)\.severity\s*[=:]\s*(?<value>.*?))\s*(?:[#;].*)?$", RegexOptions.IgnoreCase);
    private static readonly Regex NamedId = new(@"\G(?:Attribute)?\s*\(\s*""[^""]*""\s*,\s*""(?<id>[^""]+)""(?<reason>\s*,\s*Justification\s*=\s*""[^""]+"")?");

    protected override IEnumerable<Finding> Findings(Repository repo)
    {
        if (!repo.IsCore) return [];
        var switches = new Switches(repo.Rules(RuleFileName));
        var files = repo.Files("", "").Where(f => IsBuildFile(f.Path)).Select(f => (f.Path, f.File, Text: f.File.GetText(repo.Cancellation)!)).ToList();
        return files.Any(f => f.Path == "Directory.Build.props")
            ? files.SelectMany(f => Find(f.Path, f.Text.ToString(), switches), (f, found) => (Place.OfLine(f.File, f.Text, found.Line), found.Message))
            : throw new RuleDataException(Location.None, "Directory.Build.props is read as an additional file (Directory.Build.props)");
    }

    public static bool IsBuildFile(string path)
    {
        var name = path.Substring(path.LastIndexOf('/') + 1);
        return !path.StartsWith("tools/", StringComparison.Ordinal)
            && (name.StartsWith("Directory.Build.", StringComparison.Ordinal) || name == RootConfig || BuildExtensions.Any(e => name.EndsWith(e, StringComparison.Ordinal)));
    }

    public static IEnumerable<(int Line, string Message)> Find(string path, string text, Switches switches)
    {
        if (path.EndsWith(".rsp", StringComparison.Ordinal)) return [(1, $"{path}: a response file can set any property: none is read")];
        if (path.EndsWith("config", StringComparison.Ordinal)) return Config(path, text, switches);
        var found = Suppressions(text).Select(s => (s.Line, $"{path}: names the {SuppressionName} attribute")).ToList();
        XDocument document;
        try { document = XDocument.Parse(text, LoadOptions.SetLineInfo); }
        catch (XmlException e) { return [(1, $"{path}: not read as XML: {e.Message}")]; }
        found.AddRange(document.Descendants().SelectMany(e => Element(path, e, switches).Select(m => (((IXmlLineInfo)e).LineNumber, m))));
        if (path == "Directory.Build.props" && !document.Descendants().Any(e => IsReference(e, switches) && e.Attribute("Include") is not null))
            found.Add((1, $"{path}: no ProjectReference includes {switches.Reference}"));
        return found;
    }

    private static IEnumerable<(int Line, string Message)> Config(string path, string text, Switches switches)
    {
        var lines = SourceText.From(text).Lines.Select(l => (Line: l.LineNumber + 1, Text: l.ToString())).ToList();
        var subsets = lines.SelectMany(l => switches.Subset.Where(s => l.Text.IndexOf("build_property." + s.Name, StringComparison.OrdinalIgnoreCase) >= 0).Take(1),
            (l, s) => (l.Line, $"{path}: names build_property.{s.Name}: {SubsetOnly}"));
        var roots = lines.Where(l => path != RootConfig && OwnRoot.IsMatch(l.Text))
            .Select(l => (l.Line, $"{path}: root = true drops the severities the root {RootConfig} sets"));
        var lowered = Lowered(text, switches).Where(s => path != RootConfig || !switches.Off.Contains((s.Section, s.Id)))
            .Select(s => (s.Line, $"{path}: sets {s.Id} to {s.Value}: it stays an error, but for a file with an off row in {RuleFileName}"));
        return subsets.Concat(roots).Concat(lowered);
    }

    public static IEnumerable<(int Line, string Section, string Id, string Value)> Lowered(string text, Switches switches)
    {
        var section = "";
        foreach (var line in SourceText.From(text).Lines)
        {
            var parts = SectionOrSeverity.Match(line.ToString()).Groups;
            if (parts["section"].Success) section = parts["section"].Value;
            if (switches.Names(parts["id"].Value) is not null && !string.Equals(parts["value"].Value, "error", StringComparison.OrdinalIgnoreCase))
                yield return (line.LineNumber + 1, section, parts["id"].Value, parts["value"].Value);
        }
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
        if (switches.Quiet.Contains(name) && switches.Names(e.Value) is { } quieted)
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

    public static IEnumerable<(int Line, string? Id, bool HasReason)> Suppressions(string text)
    {
        for (var at = text.IndexOf(SuppressionName, StringComparison.Ordinal); at >= 0; at = text.IndexOf(SuppressionName, at + 1, StringComparison.Ordinal))
        {
            var id = NamedId.Match(text, at + SuppressionName.Length);
            yield return (text.Take(at).Count(c => c == '\n') + 1, id.Success ? id.Groups["id"].Value : null, id.Groups["reason"].Success);
        }
    }
}

public sealed class Switches
{
    public Switches(RuleFile rules)
    {
        rules.OnlyKeys("reference", "condition", "setting", "quiet", "id", "attribute", "off", "subset");
        Subset = [.. rules.Keyed("subset").Select(s => (s.Row.Fields[1], s.Row.Fields.Length > 2 ? s.Row.Fields[2] : null))];
        Reference = rules.One("reference").Value;
        Condition = rules.One("condition").Value;
        Settings = [.. rules.Values("setting")];
        Quiet = [.. rules.Values("quiet")];
        Ids = [.. rules.Values("id")];
        Attributes = LetOff(rules, "attribute");
        Off = LetOff(rules, "off");
    }

    public string Reference { get; }
    public string ReferenceName => Reference.Substring(Reference.LastIndexOf('/') + 1);
    public string Condition { get; }
    public IReadOnlyList<string> Settings { get; }
    public IReadOnlyList<string> Quiet { get; }
    public IReadOnlyList<string> Ids { get; }
    public IReadOnlyList<(string Path, string Id)> Attributes { get; }
    public IReadOnlyList<(string Path, string Id)> Off { get; }
    public IReadOnlyList<(string Name, string? File)> Subset { get; }

    public string? Names(string text) => Ids.FirstOrDefault(id => Regex.IsMatch(text, $@"(?<!\w){id}(?!(?<=\d)\w)", RegexOptions.IgnoreCase));

    private static IReadOnlyList<(string Path, string Id)> LetOff(RuleFile rules, string key) =>
        [.. rules.Keyed(key).Select(a => a.Row.Fields is { Length: >= 4 } f ? (f[1], f[2])
            : throw rules.Error(rules.At(a.Row), $"expected \"{key} <file> <id> <reason>\": {a.Row.Text}"))];
}
