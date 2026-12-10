using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0004: the project order of AGENTS.md "Projects and dependency rules" (Rules/project-references.txt): each project
/// under src/ references, in its own project file, exactly the projects its row lists, every project has a row, and the
/// hosts of a never row reach each other through no chain of references. Read once, in Aml.Core's compilation, from the
/// project files given as additional files. Not seen: a reference added through a Directory.Build file.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ProjectReferencesAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0004";
    public const string RuleFileName = "project-references.txt";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Project references");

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
        var rules = repo.Rules(RuleFileName);
        var projects = Projects(repo, context.CancellationToken);
        if (rules.Rows.FirstOrDefault(r => !r.Fields[0].EndsWith(":", StringComparison.Ordinal) && (r.Fields[0] != "never" || r.Fields.Length != 3)) is { } odd)
            throw rules.Error(rules.At(odd), $"expected \"<project>: <references>\" or \"never <project> <project>\": {odd.Text}");
        var named = rules.Rows.Where(r => r.Fields[0].EndsWith(":", StringComparison.Ordinal)).ToList();
        rules.Distinct(named, r => r.Fields[0]);
        var rows = named.ToDictionary(r => r.Fields[0].TrimEnd(':'), r => r);
        foreach (var (name, project) in projects.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => (p.Key, p.Value)))
        {
            if (!rows.TryGetValue(name, out var row))
            {
                context.At(Rule, project.Location, $"{name} has no row in {RuleFileName}");
                continue;
            }
            var expected = row.Fields.Skip(1).OrderBy(r => r, StringComparer.Ordinal);
            if (!expected.SequenceEqual(project.References.OrderBy(r => r, StringComparer.Ordinal)))
                context.At(Rule, rules.At(row), $"{name} references {string.Join(", ", project.References.OrderBy(r => r, StringComparer.Ordinal))}; its row lists {string.Join(", ", expected)}");
        }
        foreach (var (name, row) in rows.Where(r => !projects.ContainsKey(r.Key)).Select(r => (r.Key, r.Value)))
            context.At(Rule, rules.At(row), $"{RuleFileName} lists {name}, which is no project under src/");
        foreach (var row in rules.Rows.Where(r => r.Fields[0] == "never"))
        {
            var (host, other) = (row.Fields[1], row.Fields[2]);
            if (!projects.ContainsKey(host) || !projects.ContainsKey(other))
                context.At(Rule, rules.At(row), $"{RuleFileName}: a never row names no project under src/: {row.Text}");
            else if (Reached(projects, host).Contains(other)) context.At(Rule, rules.At(row), $"{host} reaches {other} through its project references");
        }
    }

    private static HashSet<string> Reached(Dictionary<string, Project> projects, string host)
    {
        var reached = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>([host]);
        while (queue.Count > 0)
            foreach (var next in projects.TryGetValue(queue.Dequeue(), out var p) ? p.References.Where(reached.Add) : [])
                queue.Enqueue(next);
        return reached;
    }

    public sealed class Project(string path, XDocument document, Location location)
    {
        public string Path { get; } = path;
        public XDocument Document { get; } = document;
        public Location Location { get; } = location;

        public List<string> References { get; } = document.Descendants().Where(e => e.Name.LocalName == "ProjectReference")
            .Select(e => e.Attribute("Include")?.Value is { Length: > 0 } include
                ? System.IO.Path.GetFileNameWithoutExtension(include.Replace('\\', '/'))
                : throw new RuleDataException(location, $"{path}: a ProjectReference without Include ({e}) is not read by this rule"))
            .ToList();
    }

    /// <summary>Every project file under src/, by its name.</summary>
    public static Dictionary<string, Project> Projects(Repository repo, CancellationToken cancellationToken) =>
        repo.Files("src/", ".csproj")
            .Select(f => (f.Path, f.File, Text: f.File.GetText(cancellationToken)))
            .Where(f => f.Text is not null)
            .ToDictionary(f => System.IO.Path.GetFileNameWithoutExtension(f.Path), f => new Project(f.Path,
                XDocument.Parse(f.Text!.ToString(), LoadOptions.SetLineInfo),
                Location.Create(f.File.Path, default, f.Text.Lines.GetLinePositionSpan(default))), StringComparer.Ordinal);
}
