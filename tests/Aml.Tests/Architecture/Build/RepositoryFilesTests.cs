using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Aml.Analyzers;
using Aml.Core.Cases.Codes;
using Microsoft.CodeAnalysis.Text;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(BuildSwitchesAnalyzer), typeof(SqlModulesAnalyzer))]
public class RepositoryFilesTests
{
    private const int MaxDocumentBytes = 20_480;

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
    public void A_document_is_small_enough_to_load_for_one_task_and_tells_no_working_date() =>
        Assert.Empty(Documents().SelectMany(f => TooLong(f).Concat(Dated(f))));

    [Fact]
    public void Every_link_between_documents_and_every_document_a_code_names_is_there()
    {
        var documents = Documents().Concat(Files("handoff/", "*.md")).Concat(Files(".claude/skills/", "*.md")).ToList();
        var links = documents.SelectMany(f => Regex.Matches(File.ReadAllText(Full(f)), @"\]\((?!https?:|mailto:)([^)\s]+)\)").Select(m => (From: f, To: Target(f, m.Groups[1].Value))));
        var named = CodeCatalog.Table.All.Values.Select(e => (From: e.Code, To: e.Doc));

        Assert.Empty(links.Concat(named).Where(l => !IsThere(l.To)).Select(l => $"{l.From}: {l.To}").Distinct());
    }

    private static IEnumerable<string> Documents() =>
        Files("docs/", "*.md").Concat(Files("deploy/", "*.md")).Concat(Files("tools/", "*.md")).Append("AGENTS.md");

    private static IEnumerable<string> TooLong(string document) =>
        Encoding.UTF8.GetByteCount(File.ReadAllText(Full(document)).ReplaceLineEndings("\n")) is > MaxDocumentBytes and var length ? [$"{document}: {length} bytes, at most {MaxDocumentBytes}; split it by task"] : [];

    private static IEnumerable<string> Dated(string document) =>
        File.ReadLines(Full(document)).Index().Where(l => Regex.IsMatch(Regex.Replace(l.Item, "`[^`]*`", ""), @"\b202[67]-\d\d-\d\d\b")).Select(l => $"{document}:{l.Index + 1}: a working date");

    private static string Target(string from, string link)
    {
        var parts = link.Split('#', 2);
        var path = parts[0].Length == 0 ? from : Path.GetRelativePath(Root.FullName, Path.GetFullPath(Path.Combine(Root.FullName, Path.GetDirectoryName(from)!, parts[0]))).Replace('\\', '/');
        return parts is [_, var anchor] ? $"{path}#{anchor}" : path;
    }

    private static bool IsThere(string target)
    {
        var parts = target.Split('#', 2);
        return Path.Exists(Full(parts[0])) && (parts is not [_, var anchor] || Anchors(parts[0]).Contains(anchor));
    }

    private static HashSet<string> Anchors(string document) =>
        [.. File.ReadLines(Full(document)).Where(l => l.StartsWith('#')).Select(AnchorOf)];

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
