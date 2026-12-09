using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Aml.Tests.Unit.Architecture;

/// <summary>
/// The project order of AGENTS.md "Projects and dependency rules", read from the project files and the source text (comments
/// and literals masked, interpolation holes read as code): each project references exactly today's projects; Core takes no
/// package, builds on the plain SDK and names neither Services nor Infra; Infra names nothing of Services but its ports; the
/// platform names none of the namespaces that decide about a customer; and Core reaches no clock, chance, file, network,
/// process or console beyond a ratcheted list of uses.
/// Not seen: a project reference added through the root Directory.Build.props/.targets or a file they import (references are
/// read from each csproj only; the package check reads the root files themselves); a type reached through an alias, a var, a
/// generic argument or a using static; a hole of a raw string with more than one $; a use spelled other than the patterns.
/// </summary>
public class ProjectDirectionTests
{
    // One row a project under src/: the projects it references directly, today.
    public static readonly TheoryData<string, string[]> ProjectReferences = new()
    {
        { "Aml.Core", [] },
        { "Aml.Services", ["Aml.Core"] },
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

    // The platform decides nothing about a customer: no file of it names these Core namespaces, by a using or a qualified name.
    [Theory]
    [InlineData("Identity")]
    [InlineData("Assessment")]
    [InlineData("Scoring")]
    [InlineData("Explanation")]
    [InlineData("CaseState")]
    public void The_platform_names_no_deciding_namespace(string name)
    {
        var pattern = new Regex($@"(?<![\w.@])(?:global\s*::\s*)?(?:@?Aml\s*\.\s*)?@?Core\s*\.\s*@?{name}\b");
        var uses = SourceFiles("Aml.Platform").Append((Path: ProjectFile("Aml.Platform"), Code: File.ReadAllText(ProjectFile("Aml.Platform"))))
            .Where(f => pattern.IsMatch(f.Code)).Select(f => f.Path).ToList();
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
        ["System.IO"] = new(@"\bSystem\s*\.\s*IO\b|" + Typed(IoTypes) + "|"
            + Static("Path", "GetFileName|GetFileNameWithoutExtension|GetExtension|GetDirectoryName|GetFullPath|GetRelativePath|GetTempPath"
                + "|GetTempFileName|GetRandomFileName|GetPathRoot|GetInvalidFileNameChars|GetInvalidPathChars|Combine|Join|ChangeExtension"
                + "|HasExtension|IsPathRooted|IsPathFullyQualified|EndsInDirectorySeparator|TrimEndingDirectorySeparator|Exists"
                + "|DirectorySeparatorChar|AltDirectorySeparatorChar|PathSeparator|VolumeSeparatorChar") + "|"
            + Static("File|Directory", @"Exists|Open\w*|Read\w*|Write\w*|Append\w*|Create\w*|Delete|Move|Copy|Enumerate\w*|GetFiles|GetDirectories"
                + @"|GetFileSystemEntries|GetCurrentDirectory|SetCurrentDirectory|GetLastWriteTime\w*|GetCreationTime\w*|GetAttributes|SetAttributes")),
        ["System.Net"] = new(@"\bSystem\s*\.\s*Net\b|" + Typed(NetTypes) + "|"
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
    };

    // The ratchet: today's uses, one line each. A new use fails; a use removed from the code must be removed here.
    private static readonly (string Pattern, string File)[] AllowedCoreUses =
    [
        ("System.IO", "src/Aml.Core/Normalization/EmbeddedTables.cs"),     // StreamReader over the assembly's embedded tables
        ("System.Net", "src/Aml.Core/Pages/SearchRules.cs"),               // IPAddress.TryParse: a found host that is an address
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
    public void Core_uses_no_ambient_resource_beyond_the_listed_files(string name)
    {
        var uses = SourceFiles("Aml.Core").SelectMany(f => CorePatterns[name].Matches(f.Code)
            .Select(m => (f.Path, Line: 1 + f.Code.AsSpan(0, m.Index).Count('\n'), Text: m.Value))).ToList();
        var allowed = AllowedCoreUses.Where(a => a.Pattern == name).Select(a => a.File).Order(StringComparer.Ordinal).ToList();
        var files = uses.Select(u => u.Path).Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.True(allowed.SequenceEqual(files),
            $"Allowed: {string.Join(", ", allowed)}{Environment.NewLine}Uses:{Environment.NewLine}"
            + string.Join(Environment.NewLine, uses.Select(u => $"{u.Path}:{u.Line}: {u.Text}")));
    }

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
