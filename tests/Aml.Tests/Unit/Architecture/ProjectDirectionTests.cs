using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Aml.Tests.Unit.Architecture;

/// <summary>
/// The project order of AGENTS.md "Projects and dependency rules", read from the project files and the source text (comments
/// and literals masked, interpolation holes read as code): each project references exactly the projects listed here; Core takes no
/// package, builds on the plain SDK and names neither Services nor Infra; Infra names nothing of Services but its ports; the
/// platform and the contracts name none of the namespaces that decide about a customer; and Core reaches no clock, chance,
/// file, network, process, console or System.Text.Json beyond a ratcheted list of uses.
/// Not seen: a project reference added through the root Directory.Build.props/.targets or a file they import (references are
/// read from each csproj only; the package check reads the root files themselves); a type reached through an alias, a var, a
/// generic argument or a using static; a hole of a raw string with more than one $; a use spelled other than the patterns.
/// The one such reference is build/Aml.Analyzers, an analyzer that brings no assembly (ReferenceOutputAssembly=false).
/// </summary>
public class ProjectDirectionTests
{
    // One row a project under src/: the projects it references directly, today.
    public static readonly TheoryData<string, string[]> ProjectReferences = new()
    {
        { "Aml.Core", [] },
        { "Aml.Contracts", ["Aml.Core"] },
        { "Aml.Services", ["Aml.Contracts", "Aml.Core"] },
        { "Aml.Infra", ["Aml.Core", "Aml.Services"] },
        { "Aml.Hosting", ["Aml.Infra", "Aml.Services"] },
        { "Aml.Api", ["Aml.Hosting", "Aml.Infra", "Aml.Services"] },
        { "Aml.Platform", ["Aml.Hosting"] },
    };

    [Theory]
    [MemberData(nameof(ProjectReferences))]
    public void Each_project_references_exactly_its_listed_projects(string project, string[] expected) =>
        Assert.Equal(expected.Order(StringComparer.Ordinal), References(project).Order(StringComparer.Ordinal));

    [Fact]
    public void Every_project_under_src_has_a_row()
    {
        var listed = ProjectReferences.Select(row => row.Data.Item1).Order(StringComparer.Ordinal);
        var found = SrcFiles("*.csproj").Select(Path.GetFileNameWithoutExtension).OfType<string>().Order(StringComparer.Ordinal);
        Assert.Equal(listed, found);
    }

    [Theory]
    [InlineData("Aml.Api", "Aml.Platform")]
    [InlineData("Aml.Platform", "Aml.Api")]
    public void The_two_hosts_never_reach_each_other(string host, string other)
    {
        var reached = new HashSet<string>();
        var queue = new Queue<string>([host]);
        while (queue.TryDequeue(out var project))
            foreach (var next in References(project).Where(reached.Add)) queue.Enqueue(next);
        Assert.DoesNotContain(other, reached);
    }

    private static readonly string[] BuildFiles = ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"];

    // Core's project file and the build files at the root, the only ones that apply to it (no build file under src/).
    [Fact]
    public void Core_has_no_package_and_no_framework_reference()
    {
        var repo = CoreDirectionTests.RepositoryRoot();
        string[] files = [ProjectFile("Aml.Core"), .. BuildFiles.Select(f => Path.Combine(repo, f)).Where(File.Exists)];
        var items = files.SelectMany(f => XDocument.Load(f).Descendants()
            .Where(e => e.Name.LocalName is "PackageReference" or "FrameworkReference" or "GlobalPackageReference")
            .Select(e => $"{Path.GetFileName(f)}: {e.Name.LocalName} {e.Attribute("Include")?.Value}")).ToList();
        Assert.True(items.Count == 0, string.Join(Environment.NewLine, items));
    }

    [Fact]
    public void Core_builds_on_the_plain_sdk_and_no_build_file_under_src_adds_to_it()
    {
        Assert.Equal("Microsoft.NET.Sdk", XDocument.Load(ProjectFile("Aml.Core")).Root!.Attribute("Sdk")?.Value);
        Assert.Empty(SrcFiles("Directory.Build.*"));
    }

    [Fact]
    public void No_Core_file_names_Services_or_Infra()
    {
        var name = new Regex(@"(?<![\w.])(?:global\s*::\s*)?@?Aml\s*\.\s*@?(?:Services|Infra)\b");
        var violations = SourceFiles("Aml.Core").SelectMany(f => name.Matches(f.Code).Select(m => $"{f.Path}: {m.Value}")).ToList();
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    // Infra references Services only to implement its storage ports: a using or a qualified name of Aml.Services, absolute or
    // relative to Aml (Services.X inside an Aml.* namespace), other than Aml.Services.Ports, is a call into the application layer.
    [Fact]
    public void Infra_names_nothing_of_Services_but_its_ports()
    {
        var name = new Regex(@"(?<![\w.@])(?:(?:global\s*::\s*)?@?Aml\s*\.\s*)?@?Services\b(?!\s*\.\s*@?Ports\b)(?=\s*[.;])");
        var violations = SourceFiles("Aml.Infra").SelectMany(f => name.Matches(f.Code).Select(m => $"{f.Path}: {m.Value}")).ToList();
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    // The platform decides nothing about a customer, and the contracts carry Core's records without its decisions: no file of
    // either names these Core namespaces, by a using or a qualified name.
    [Theory]
    [InlineData("Aml.Platform", "Identity")]
    [InlineData("Aml.Platform", "Assessment")]
    [InlineData("Aml.Platform", "Scoring")]
    [InlineData("Aml.Platform", "Explanation")]
    [InlineData("Aml.Platform", "CaseState")]
    [InlineData("Aml.Platform", "Cases")]
    [InlineData("Aml.Platform", "Screening")]
    [InlineData("Aml.Contracts", "Identity")]
    [InlineData("Aml.Contracts", "Assessment")]
    [InlineData("Aml.Contracts", "Scoring")]
    [InlineData("Aml.Contracts", "Explanation")]
    [InlineData("Aml.Contracts", "CaseState")]
    public void The_platform_and_the_contracts_name_no_deciding_namespace(string project, string name)
    {
        // Screening.Stage is the public text reading, not Screening.
        var pattern = new Regex($@"(?<![\w.@])(?:global\s*::\s*)?(?:@?Aml\s*\.\s*)?@?Core\s*\.\s*@?{name}\b(?!\s*\.\s*@?Stage\b)");
        var uses = SourceFiles(project).Append((Path: ProjectFile(project), Code: File.ReadAllText(ProjectFile(project))))
            .Where(f => pattern.IsMatch(f.Code)).Select(f => f.Path).ToList();
        Assert.True(uses.Count == 0, string.Join(Environment.NewLine, uses));
    }

    // The platform's clients are public text reading's: the code catalog their answer checks need is the Case's, given to them
    // by the composition root.
    [Fact]
    public void No_platform_client_names_the_code_catalog()
    {
        var pattern = new Regex(@"(?<![\w.@])(?:global\s*::\s*)?(?:@?Aml\s*\.\s*)?@?Core\s*\.\s*@?Codes\b");
        var uses = SourceFiles("Aml.Infra").Where(f => f.Path.StartsWith("src/Aml.Infra/Platform/", StringComparison.Ordinal) && pattern.IsMatch(f.Code))
            .Select(f => f.Path).ToList();
        Assert.True(uses.Count == 0, string.Join(Environment.NewLine, uses));
    }

    // A static member of one of the types, written bare or qualified by its namespace, not as a member of something else.
    private static string Static(string types, string members) =>
        $@"(?:\bSystem(?:\s*\.\s*\w+)*\s*\.\s*|(?<![\w.@]))(?:{types})\s*\.\s*(?:{members})\b";

    // A constructed or declared variable, parameter, field or property of one of the types.
    private static string Typed(string types) =>
        $@"\bnew\s+(?:System(?:\s*\.\s*\w+)*\s*\.\s*)?(?:{types})\b|(?<![\w.@])(?:{types})\s*\??\s+@?[\p{{L}}_]\w*\s*[=;,){{]";

    private const string IoTypes = "FileInfo|DirectoryInfo|DriveInfo|FileSystemWatcher|Stream|FileStream|MemoryStream|BufferedStream"
        + "|StreamReader|StreamWriter|StringReader|StringWriter|TextReader|TextWriter|BinaryReader|BinaryWriter";
    private const string NetTypes = "HttpClient|HttpRequestMessage|HttpResponseMessage|HttpContent|HttpMessageHandler|Socket|TcpClient|UdpClient|WebClient";

    private static readonly Dictionary<string, Regex> CorePatterns = new()
    {
        ["System.IO"] = new(@"\bSystem\s*\.\s*IO\b" + QualifiedRest + "|" + Typed(IoTypes) + "|"
            + Static("Path", "GetFileName|GetFileNameWithoutExtension|GetExtension|GetDirectoryName|GetFullPath|GetRelativePath|GetTempPath"
                + "|GetTempFileName|GetRandomFileName|GetPathRoot|GetInvalidFileNameChars|GetInvalidPathChars|Combine|Join|ChangeExtension"
                + "|HasExtension|IsPathRooted|IsPathFullyQualified|EndsInDirectorySeparator|TrimEndingDirectorySeparator|Exists"
                + "|DirectorySeparatorChar|AltDirectorySeparatorChar|PathSeparator|VolumeSeparatorChar") + "|"
            + Static("File|Directory", @"Exists|Open\w*|Read\w*|Write\w*|Append\w*|Create\w*|Delete|Move|Copy|Enumerate\w*|GetFiles|GetDirectories"
                + @"|GetFileSystemEntries|GetCurrentDirectory|SetCurrentDirectory|GetLastWriteTime\w*|GetCreationTime\w*|GetAttributes|SetAttributes")),
        ["System.Net"] = new(@"\bSystem\s*\.\s*Net\b" + QualifiedRest + "|" + Typed(NetTypes) + "|"
            + Static("IPAddress", @"Parse|TryParse|Any|Loopback|None|Broadcast|IPv6\w*|IsLoopback") + "|" + Static("Dns", @"Get\w*|Resolve\w*")),
        ["Task.Run"] = new(Static("Task", "Run")),
        ["Task.Delay"] = new(Static("Task", "Delay")),
        ["Thread.Sleep"] = new(Static("Thread", "Sleep")),
        ["Environment."] = new(Static("Environment", @"GetEnvironmentVariable\w*|SetEnvironmentVariable|ExpandEnvironmentVariables|Exit|FailFast"
            + @"|MachineName|UserName|UserDomainName|ProcessorCount|ProcessId|TickCount\w*|NewLine|CurrentDirectory|GetCommandLineArgs"
            + @"|CommandLine|OSVersion|Is64Bit\w*|StackTrace|GetFolderPath|Version|SystemDirectory|CurrentManagedThreadId")),
        ["Console."] = new(Static("Console", @"Write\w*|Read\w*|Out|Error|In|Clear|Beep|SetOut|SetError|SetIn|Title|ForegroundColor"
            + "|BackgroundColor|ResetColor|KeyAvailable")),
        ["DateTime.Now"] = new(Static("DateTime", "Now")),
        ["DateTime.UtcNow"] = new(Static("DateTime", "UtcNow")),
        ["DateTime.Today"] = new(Static("DateTime", "Today")),
        ["DateTimeOffset.Now"] = new(Static("DateTimeOffset", "Now")),
        ["DateTimeOffset.UtcNow"] = new(Static("DateTimeOffset", "UtcNow")),
        ["TimeProvider.System"] = new(Static("TimeProvider", "System")),
        ["Guid.NewGuid"] = new(Static("Guid", "NewGuid")),
        ["Guid.CreateVersion7"] = new(Static("Guid", "CreateVersion7")),
        ["Random"] = new(Typed("Random") + "|" + Static("Random", "Shared")),
        ["RandomNumberGenerator"] = new(Typed("RandomNumberGenerator") + "|" + Static("RandomNumberGenerator", @"\w+")),
        ["Stopwatch"] = new(Typed("Stopwatch") + "|" + Static("Stopwatch", "StartNew|GetTimestamp|GetElapsedTime|Frequency|IsHighResolution")),
        ["System.Text.Json"] = new(@"\bSystem\s*\.\s*Text\s*\.\s*Json\b" + QualifiedRest + @"|(?<![\w.@])Json[A-Z]\w*"),
    };

    // The rest of a qualified name, so a use names the member it reaches, not only its namespace.
    private const string QualifiedRest = @"(?:\s*\.\s*\w+)*";

    // The ratchet: the uses in the code of each listed file, as matched (white space runs as one space), once per occurrence. A
    // new use, one more of a listed use, or a listed use the code no longer has fails.
    private static readonly (string Pattern, string File, string[] Uses)[] AllowedCoreUses =
    [
        // StreamReader over the assembly's embedded tables
        ("System.IO", "src/Aml.Core/Normalization/EmbeddedTables.cs", ["new StreamReader", "new StreamReader"]),
        // IPAddress.TryParse: a found host that is an address
        ("System.Net", "src/Aml.Core/Pages/SearchRules.cs", ["System.Net.IPAddress.TryParse", "System.Net.IPAddress.TryParse"]),
        // How a record is written is Aml.Contracts' (CaseJson); these remain, each for the reason given.
        // JsonIgnore: a computed view of the hit's digests
        ("System.Text.Json", "src/Aml.Core/Explanation/Explanation.cs", ["System.Text.Json.Serialization.JsonIgnore"]),
        // the match weight's parameter file is JSON, read by the rule
        ("System.Text.Json", "src/Aml.Core/Identity/FellegiSunter.cs", ["System.Text.Json", "System.Text.Json.Serialization",
            "JsonSerializerOptions", "JsonSerializerOptions", "JsonSerializerOptions", "JsonSerializerDefaults", "JsonUnmappedMemberHandling",
            "JsonConverter", "JsonTokenType", "JsonException", "JsonException", "JsonException", "JsonSerializer", "JsonSerializer"]),
        // a code is its enum name in SNAKE_CASE_UPPER, as stored
        ("System.Text.Json", "src/Aml.Core/Shared/EnumCodes.cs", ["System.Text.Json", "JsonNamingPolicy"]),
        // JsonIgnore: a value read in the process, never stored
        ("System.Text.Json", "src/Aml.Core/Shared/Evidence.cs", ["System.Text.Json.Serialization.JsonIgnore"]),
        // JsonConstructor: which constructor reads a PartialDate
        ("System.Text.Json", "src/Aml.Core/Shared/Model.cs", ["System.Text.Json.Serialization", "JsonConstructor"]),
        // JsonIgnore: omitted defaults; a value read in the process
        ("System.Text.Json", "src/Aml.Core/Subjects/Subjects.cs", ["System.Text.Json.Serialization",
            "JsonIgnore", "JsonIgnore", "JsonIgnore", "JsonIgnoreCondition", "JsonIgnoreCondition"]),
    ];

    [Theory]
    [InlineData("System.IO")]
    [InlineData("System.Net")]
    [InlineData("Task.Run")]
    [InlineData("Task.Delay")]
    [InlineData("Thread.Sleep")]
    [InlineData("Environment.")]
    [InlineData("Console.")]
    [InlineData("DateTime.Now")]
    [InlineData("DateTime.UtcNow")]
    [InlineData("DateTime.Today")]
    [InlineData("DateTimeOffset.Now")]
    [InlineData("DateTimeOffset.UtcNow")]
    [InlineData("TimeProvider.System")]
    [InlineData("Guid.NewGuid")]
    [InlineData("Guid.CreateVersion7")]
    [InlineData("Random")]
    [InlineData("RandomNumberGenerator")]
    [InlineData("Stopwatch")]
    [InlineData("System.Text.Json")]
    public void Core_uses_no_ambient_resource_beyond_the_listed_uses(string name)
    {
        var violations = RatchetViolations(name, SourceFiles("Aml.Core"), AllowedCoreUses);
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Theory]
    [InlineData("[JsonIgnore] int A;\n[JsonIgnore] int B;", "")]
    [InlineData("[JsonIgnore] int A;\n[JsonIgnore] int B;\n[JsonIgnore] int C;", "x.cs:3: JsonIgnore, not listed")]
    [InlineData("[JsonIgnore] int A;\nvar s = JsonSerializer.Serialize(A);", "x.cs:2: JsonSerializer, not listed|x.cs: JsonIgnore, listed but not used")]
    [InlineData("[JsonIgnore] int A;", "x.cs: JsonIgnore, listed but not used")]
    public void The_ratchet_holds_each_listed_file_to_its_listed_uses(string code, string expected)
    {
        (string, string, string[])[] allowed = [("System.Text.Json", "x.cs", ["JsonIgnore", "JsonIgnore"])];
        var violations = RatchetViolations("System.Text.Json", [("x.cs", Code(code)), ("y.cs", Code("int B;"))], allowed);
        Assert.Equal(expected, string.Join('|', violations));
    }

    [Fact]
    public void The_ratchet_fails_a_use_in_a_file_not_listed() =>
        Assert.Equal(["y.cs:1: System.Text.Json.Serialization.JsonIgnore, not listed"],
            RatchetViolations("System.Text.Json", [("y.cs", Code("[System . Text.Json.Serialization.JsonIgnore] int A;"))], [("System.Text.Json", "x.cs", [])]));

    private static List<string> RatchetViolations(string name, IEnumerable<(string Path, string Code)> files,
        IEnumerable<(string Pattern, string File, string[] Uses)> allowed)
    {
        var left = allowed.Where(a => a.Pattern == name).ToDictionary(a => a.File, a => a.Uses.ToList());
        var violations = new List<string>();
        foreach (var (path, code) in files)
            foreach (Match m in CorePatterns[name].Matches(code))
            {
                var use = Whitespace.Replace(SpacedDot.Replace(m.Value, "."), " ");
                if (left.TryGetValue(path, out var uses) && uses.Remove(use)) continue;
                violations.Add($"{path}:{1 + code.AsSpan(0, m.Index).Count('\n')}: {use}, not listed");
            }
        violations.AddRange(left.SelectMany(f => f.Value.Select(u => $"{f.Key}: {u}, listed but not used")));
        return violations;
    }

    private static readonly Regex Whitespace = new(@"\s+");
    private static readonly Regex SpacedDot = new(@"\s*\.\s*");

    [Theory]
    [InlineData("System.IO", "record R(string Path, string File);", false)]
    [InlineData("System.IO", "var n = r.Path.Length + r.File.Trim().Length + File.Length;", false)]
    [InlineData("System.IO", "enum Source { File, Stream, Path }", false)]
    [InlineData("System.IO", "var s = Source.Stream;", false)]
    [InlineData("System.IO", "var x = Path.GetFileName(name);", true)]
    [InlineData("System.IO", "var x = System.IO.Path.GetFileName(name);", true)]
    [InlineData("System.IO", "var t = File.ReadAllText(p);", true)]
    [InlineData("System.IO", "using var reader = new StreamReader(stream);", true)]
    [InlineData("System.IO", "static string Read(Stream stream) => \"\";", true)]
    [InlineData("System.IO", "var s = $\"name {Path.GetFileName(p)}\";", true)]
    [InlineData("System.IO", "var s = \"Path.GetFileName(p)\";", false)]
    [InlineData("System.Net", "record Host(string IPAddress);", false)]
    [InlineData("System.Net", "var ok = IPAddress.TryParse(h, out _);", true)]
    [InlineData("System.Net", "var ok = System.Net.IPAddress.TryParse(h, out _);", true)]
    [InlineData("Environment.", "var e = ctx.Environment.Name;", false)]
    [InlineData("Environment.", "record Run(string Environment);", false)]
    [InlineData("Environment.", "var v = Environment.GetEnvironmentVariable(\"X\");", true)]
    [InlineData("Console.", "var c = ui.Console.Width;", false)]
    [InlineData("Console.", "Console.WriteLine(x);", true)]
    [InlineData("Random", "enum Pick { First, Random } var p = Pick.Random;", false)]
    [InlineData("Random", "record Draw(bool Random);", false)]
    [InlineData("Random", "var r = new Random(1);", true)]
    [InlineData("Random", "var n = Random.Shared.Next();", true)]
    [InlineData("Random", "private readonly Random rng = new();", true)]
    [InlineData("RandomNumberGenerator", "var b = RandomNumberGenerator.GetBytes(4);", true)]
    [InlineData("Stopwatch", "record Timing(TimeSpan Stopwatch);", false)]
    [InlineData("Stopwatch", "var s = Stopwatch.StartNew();", true)]
    [InlineData("DateTime.UtcNow", "record R(DateTime UtcNow);", false)]
    [InlineData("DateTime.UtcNow", "var d = DateTime.UtcNow;", true)]
    [InlineData("DateTime.UtcNow", "var s = $\"at {DateTime.UtcNow:O}\";", true)]
    [InlineData("DateTime.UtcNow", "var s = \"DateTime.UtcNow\"; // DateTime.UtcNow", false)]
    [InlineData("DateTime.Today", "var d = System.DateTime.Today;", true)]
    [InlineData("TimeProvider.System", "var t = TimeProvider.System.GetUtcNow();", true)]
    [InlineData("Guid.CreateVersion7", "var g = Guid.CreateVersion7();", true)]
    [InlineData("Task.Delay", "await Task.Delay(10);", true)]
    [InlineData("Thread.Sleep", "Thread.Sleep(10);", true)]
    [InlineData("System.Text.Json", "record R(string Json); var s = p.ToJson();", false)]
    [InlineData("System.Text.Json", "using System.Text.Json;", true)]
    [InlineData("System.Text.Json", "[JsonIgnore] public int X { get; init; }", true)]
    [InlineData("System.Text.Json", "var s = JsonSerializer.Serialize(x);", true)]
    public void A_pattern_matches_uses_not_identifiers(string name, string code, bool use) =>
        Assert.Equal(use, CorePatterns[name].IsMatch(Code(code)));

    private static IEnumerable<string> References(string project) =>
        XDocument.Load(ProjectFile(project)).Descendants().Where(e => e.Name.LocalName == "ProjectReference")
            .Select(e => Path.GetFileNameWithoutExtension(e.Attribute("Include")!.Value.Replace('\\', '/')));

    private static string ProjectFile(string project) =>
        Path.Combine(CoreDirectionTests.RepositoryRoot(), "src", project, project + ".csproj");

    private static IEnumerable<string> SrcFiles(string pattern) =>
        Directory.EnumerateFiles(Path.Combine(CoreDirectionTests.RepositoryRoot(), "src"), pattern, SearchOption.AllDirectories)
            .Select(p => p.Replace('\\', '/'))
            .Where(p => !p.Contains("/bin/", StringComparison.Ordinal) && !p.Contains("/obj/", StringComparison.Ordinal));

    private static IEnumerable<(string Path, string Code)> SourceFiles(string project)
    {
        var repo = CoreDirectionTests.RepositoryRoot();
        return Directory.EnumerateFiles(Path.Combine(repo, "src", project), "*.cs", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(repo, p).Replace('\\', '/'))
            .Where(p => !p.Contains("/bin/", StringComparison.Ordinal) && !p.Contains("/obj/", StringComparison.Ordinal))
            .Select(p => (p, Code(File.ReadAllText(Path.Combine(repo, p)))));
    }

    private static readonly Regex InterpolationHole = new(@"\{((?:[^{}]|\{[^{}]*\})*)\}");

    // The text with comments and literals masked, as CoreDirectionTests masks it, but each hole of an interpolated string put
    // back (itself masked) at its place: a hole is code. Escaped {{ }} are not holes; a raw string with $$ is read as one $.
    private static string Code(string text)
    {
        var code = CoreDirectionTests.MaskNonCode(text).ToCharArray();
        foreach (Match literal in CoreDirectionTests.NonCode.Matches(text))
        {
            if (!literal.Value.StartsWith('$') && !literal.Value.StartsWith("@$", StringComparison.Ordinal)) continue;
            var body = literal.Value.Replace("{{", "  ", StringComparison.Ordinal).Replace("}}", "  ", StringComparison.Ordinal);
            foreach (Match hole in InterpolationHole.Matches(body))
                CoreDirectionTests.MaskNonCode(hole.Groups[1].Value).CopyTo(0, code, literal.Index + hole.Groups[1].Index, hole.Groups[1].Length);
        }
        return new string(code);
    }
}
