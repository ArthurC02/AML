using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ProjectReferencesAnalyzer() : RepositoryAnalyzer("AML0004", "Project references")
{
    private const string RuleFileName = "project-references.txt";

    protected override IEnumerable<Finding> Findings(Repository repo)
    {
        if (!repo.IsCore) return [];
        var rules = repo.Rules(RuleFileName);
        rules.Refuse(r => !IsProject(r) && (r.Fields[0] != "never" || r.Fields.Length != 3), "expected \"<project>: <references>\" or \"never <project> <project>\"");
        rules.Distinct(rules.Rows.Where(IsProject));
        var projects = repo.Files("src/", ".csproj").Select(f => new Project(f.Path, f.File, repo.Cancellation)).ToDictionary(p => p.Name, StringComparer.Ordinal);
        var rows = rules.Rows.ToLookup(IsProject);
        var unlisted = projects.Values.Where(p => rows[true].All(r => Listed(r) != p.Name)).Select(p => (p.Location, $"{p.Name} has no row in {RuleFileName}"));
        return rows[true].Select(r => (Row: r, Problem: Broken(r, projects))).Concat(rows[false].Select(r => (Row: r, Problem: Reaching(r, projects))))
            .Where(r => r.Problem is not null).Select(r => (rules.At(r.Row), r.Problem!)).Concat(unlisted);
    }

    private static bool IsProject(RuleRow row) => row.Fields[0].EndsWith(":", StringComparison.Ordinal);

    private static string Listed(RuleRow row) => row.Fields[0].TrimEnd(':');

    private static string? Broken(RuleRow row, Dictionary<string, Project> projects)
    {
        if (!projects.TryGetValue(Listed(row), out var project)) return $"{RuleFileName} lists {Listed(row)}, which is no project under src/";
        var expected = row.Fields.Skip(1).OrderBy(r => r, StringComparer.Ordinal).ToList();
        return expected.SequenceEqual(project.References) ? null : $"{project.Name} references {string.Join(", ", project.References)}; its row lists {string.Join(", ", expected)}";
    }

    private static string? Reaching(RuleRow row, Dictionary<string, Project> projects)
    {
        var (host, other) = (row.Fields[1], row.Fields[2]);
        if (!projects.ContainsKey(host) || !projects.ContainsKey(other)) return $"{RuleFileName}: a never row names no project under src/: {row.Text}";
        var reached = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>([host]);
        while (queue.Count > 0)
            (projects.TryGetValue(queue.Dequeue(), out var p) ? p.References : []).Where(reached.Add).ToList().ForEach(queue.Enqueue);
        return reached.Contains(other) ? $"{host} reaches {other} through its project references" : null;
    }

    private sealed class Project
    {
        public Project(string path, AdditionalText file, CancellationToken cancellationToken)
        {
            var text = file.GetText(cancellationToken)!;
            Name = Path.GetFileNameWithoutExtension(path);
            Location = Place.Of(file, text, 0);
            References = [.. XDocument.Parse(text.ToString()).Descendants().Where(e => e.Name.LocalName == "ProjectReference")
                .Select(e => e.Attribute("Include")?.Value is { Length: > 0 } include
                    ? Path.GetFileNameWithoutExtension(include.Replace('\\', '/'))
                    : throw new RuleDataException(Location, $"{path}: a ProjectReference without Include ({e}) is not read by this rule"))
                .OrderBy(r => r, StringComparer.Ordinal)];
        }

        public string Name { get; }
        public Location Location { get; }
        public IReadOnlyList<string> References { get; }
    }
}
