using System.Text.RegularExpressions;
using System.Xml.Linq;
using Aml.Analyzers;
using Microsoft.CodeAnalysis.Text;

namespace Aml.Tests.Architecture.Build;

// What the build's rules cannot see about themselves, read from the files on disk: a build file that switches off the
// analyzer meant to read it, a suppression attribute (which the compiler honours on any diagnostic), the test project's
// real wiring, module map lines outside src/, and the tables the SQL catalog's Job module names.
[Architecture(typeof(BuildSwitchesAnalyzer), typeof(ModuleMapAnalyzer), typeof(SqlModulesAnalyzer))]
public class RepositoryFilesTests
{
    private static readonly DirectoryInfo Root = FindRoot();
    private static readonly Switches Switches = Switches.Read(Rules(BuildSwitchesAnalyzer.RuleFileName));

    [Fact]
    public void No_build_file_switches_the_rules_off() =>
        Assert.Empty(Directory.EnumerateFiles(Root.FullName, "*").Select(f => Path.GetFileName(f)).Concat(Files("src/", "*")).Concat(Files("tests/", "*"))
            .Where(BuildSwitchesAnalyzer.IsBuildFile)
            .SelectMany(path => BuildSwitchesAnalyzer.Find(path, File.ReadAllText(Full(path)), Switches)).Select(f => f.Message));

    [Fact]
    public void A_suppression_attribute_is_only_one_of_the_rules_data()
    {
        var sources = Files("src/", "*").Concat(Files("tests/", "*")).Concat(Files("build/", "*")).ToList();
        var found = sources.Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
            .SelectMany(path => BuildSwitchesAnalyzer.Suppressions(File.ReadAllText(Full(path))).Select(s => (Path: path, s.Line, s.Id))).ToList();
        var allowed = Switches.Attributes.Select(a => (a.Path, a.Id)).ToHashSet();

        Assert.Empty(found.Where(f => f.Id is null || !allowed.Contains((f.Path, f.Id))).Select(f => $"{f.Path}:{f.Line}: {f.Id}"));
        Assert.All(allowed, a => Assert.Contains(found, f => (f.Path, f.Id) == a));
        Assert.DoesNotContain(sources, path => path.Contains("GlobalSuppressions", StringComparison.Ordinal));
    }

    // The analyzer list the build gave the compiler, as the test project's generated configuration holds it; a target that
    // removes the analyzers after it was written, or a compiler that does not load them, is not seen here.
    [Fact]
    public void The_built_test_project_gives_the_rules_their_properties_and_the_analyzers()
    {
        var project = new DirectoryInfo(AppContext.BaseDirectory);
        while (project is not null && !File.Exists(Path.Combine(project.FullName, "Aml.Tests.csproj"))) project = project.Parent;
        Assert.True(project is not null, $"no Aml.Tests.csproj above the test output {AppContext.BaseDirectory}");
        var output = Path.GetRelativePath(project.FullName, AppContext.BaseDirectory).Split(Path.DirectorySeparatorChar, 2);
        Assert.True(output is ["bin", _], $"the test output {AppContext.BaseDirectory} is not under the project's bin folder, so its obj twin is unknown");
        var config = File.ReadAllText(Path.Combine(project.FullName, "obj", output[1], "Aml.Tests.GeneratedMSBuildEditorConfig.editorconfig"));

        Assert.Matches(@"(?m)^build_property\.AmlRepositoryRoot = \S", config);
        Assert.Matches(@"(?m)^build_property\.ProjectDir = \S.*Aml\.Tests", config);
        Assert.Matches(@"(?m)^build_property\.AmlProductFiles = .*Aml\.Core[\\/]Aml\.Core\.csproj", config);
        Assert.Matches(@"(?m)^build_property\.AmlAnalyzers = (.*\|)?Aml\.Analyzers(\||$)", config);
    }

    [Fact]
    public void Every_module_map_line_outside_src_names_a_file_or_folder() =>
        Assert.All(File.ReadLines(Full("harness/test-modules.txt")).Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#')
            .Select(l => l.Split(' ', 2)[0]).Where(p => !p.StartsWith("src/", StringComparison.Ordinal)), p => Assert.True(Exists(p), p));

    // The queue knows no Context (pipeline-api-and-batch.md#sql-catalog): a Job statement names, as a whole word, no table the
    // schema scripts create but job, however it is joined.
    [Fact]
    public void Every_job_statement_names_only_the_job_table()
    {
        var tables = Files("src/Aml.Infra/Persistence/Scripts/Sqlite/", "*.sql")
            .SelectMany(f => Regex.Matches(File.ReadAllText(Full(f)), @"CREATE\s+TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?(\w+)", RegexOptions.IgnoreCase))
            .Select(m => m.Groups[1].Value.ToLowerInvariant()).Distinct().ToList();
        var catalog = XDocument.Load(Full("src/Aml.Infra/Persistence/Sql/Sql.sqlite.xml"));
        XNamespace ns = "urn:aml:sql:v1";
        var job = catalog.Root!.Elements(ns + "module").Single(m => (string?)m.Attribute("name") == "Job").Elements(ns + "statement").ToList();

        Assert.Contains("job", tables);
        Assert.Contains("web_page", tables);
        Assert.NotEmpty(job);
        Assert.Empty(job.SelectMany(s => tables.Where(t => t != "job" && Regex.IsMatch((string)s.Element(ns + "sql")!, $@"\b{t}\b", RegexOptions.IgnoreCase))
            .Select(t => $"{s.Attribute("id")}: {t}")));
    }

    private static bool Exists(string prefix)
    {
        var at = prefix.LastIndexOf('/', prefix.Length - 2) + 1;
        var folder = Full(prefix[..at]);
        return Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder)
            .Any(e => (Path.GetFileName(e) + (Directory.Exists(e) ? "/" : "")).StartsWith(prefix[at..], StringComparison.Ordinal));
    }

    private static IEnumerable<string> Files(string under, string pattern) =>
        Directory.EnumerateFiles(Full(under), pattern, SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Root.FullName, f).Replace('\\', '/'))
            .Where(f => !Repository.IsBuildOutput("/" + f));

    private static RuleFile Rules(string name)
    {
        var path = Full(Repository.RulesFolder + name);
        return new RuleFile(path, SourceText.From(File.ReadAllText(path)));
    }

    private static string Full(string path) => Path.Combine(Root.FullName, path);

    private static DirectoryInfo FindRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Aml.slnx"))) root = root.Parent!;
        return root;
    }
}
