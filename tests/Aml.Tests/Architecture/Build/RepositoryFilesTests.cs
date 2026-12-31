using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Aml.Analyzers;
using Microsoft.CodeAnalysis.Text;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(BuildSwitchesAnalyzer), typeof(SqlModulesAnalyzer))]
public class RepositoryFilesTests
{
    private static readonly DirectoryInfo Root = FindRoot();
    private static readonly Switches Switches = new(Rules(BuildSwitchesAnalyzer.RuleFileName));
    private static readonly string[] OpenWork = ["ready", "taken", "built", "returned", "blocked"];

    [Fact]
    public void No_build_file_switches_the_rules_off() =>
        Assert.Empty(Directory.EnumerateFiles(Root.FullName, "*").Select(f => Path.GetFileName(f)).Concat(Files("src/", "*")).Concat(Files("tests/", "*")).Concat(Files("build/", "*"))
            .Where(BuildSwitchesAnalyzer.IsBuildFile)
            .SelectMany(path => BuildSwitchesAnalyzer.Find(path, File.ReadAllText(Full(path)), Switches)).Select(f => f.Message));

    [Fact]
    public void Each_off_row_is_a_section_of_the_root_config() =>
        Assert.Equal(Switches.Off, BuildSwitchesAnalyzer.Lowered(File.ReadAllText(Full(".editorconfig")), Switches).Select(s => (s.Section, s.Id)));

    [Fact]
    public void A_suppression_attribute_is_one_of_the_rules_data_or_gives_the_reason_for_a_shape_limit()
    {
        var sources = Files("src/", "*").Concat(Files("tests/", "*")).Concat(Files("build/", "*")).ToList();
        var found = sources.Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
            .SelectMany(path => BuildSwitchesAnalyzer.Suppressions(File.ReadAllText(Full(path)))
                .Where(s => !(s.HasReason && s.Id is ParameterCountAnalyzer.Id or "S104" or "S138")).Select(s => (Path: path, s.Line, s.Id))).ToList();
        var allowed = Switches.Attributes.ToHashSet();

        Assert.Empty(found.Where(f => f.Id is null || !allowed.Contains((f.Path, f.Id))).Select(f => $"{f.Path}:{f.Line}: {f.Id}"));
        Assert.All(allowed, a => Assert.Contains(found, f => (f.Path, f.Id) == a));
        Assert.DoesNotContain(sources, path => path.Contains("GlobalSuppressions", StringComparison.Ordinal));
    }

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
        Assert.Matches(@"(?m)^build_property\.AmlAnalyzers = (.*\|)?Aml\.Analyzers(\||$)", config);
    }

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
        Assert.Contains("document", tables);
        Assert.NotEmpty(job);
        Assert.Empty(job.SelectMany(s => tables.Where(t => t != "job" && Regex.IsMatch((string)s.Element(ns + "sql")!, $@"\b{t}\b", RegexOptions.IgnoreCase))
            .Select(t => $"{s.Attribute("id")}: {t}")));
    }

    [Fact]
    public void The_rule_a_test_class_names_is_a_section_of_a_domain_document()
    {
        var rules = typeof(TestTagAttribute).Assembly.GetTypes().Select(t => t.GetCustomAttribute<TestTagAttribute>()?.Rule).OfType<string>().Distinct().ToList();
        var sections = Files("docs/domain/", "*.md").SelectMany(f => File.ReadLines(Full(f)).Where(l => l.StartsWith('#')).Select(l => f["docs/domain/".Length..] + "#" + AnchorOf(l))).ToHashSet();

        Assert.NotEmpty(rules);
        Assert.Equal([], rules.Except(sections));
    }

    [Fact]
    public void Every_handoff_file_is_open_work() =>
        Assert.All(Files("handoff/", "*.md").Where(f => f != "handoff/README.md"), f =>
            Assert.Contains(Regex.Match(File.ReadAllText(Full(f)), @"\bStatus:\W*(\w+)").Groups[1].Value, OpenWork));

    private static string AnchorOf(string heading) =>
        Regex.Replace(heading.TrimStart('#').Trim().ToLowerInvariant(), @"[^\w\- ]", "").Replace(' ', '-');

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
