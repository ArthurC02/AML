using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0009: Aml.Core reaches no clock, chance, file, network, process, console or System.Text.Json beyond a ratchet of
/// uses (Rules/core-ambient-uses.txt, one row an occurrence of a use in a file): a new use, one more of a listed use, or a
/// listed use the code no longer has fails. Read as AML0006 reads. Not seen: a type reached through an alias, a var, a
/// generic argument or a using static; a hole of a raw string with more than one $; a use spelled other than the patterns.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CoreAmbientAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0009";
    public const string RuleFileName = "core-ambient-uses.txt";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Core ambient resources");

    // A static member of one of the types, written bare or qualified by its namespace, not as a member of something else.
    private static string Static(string types, string members) =>
        $@"(?:\bSystem(?:\s*\.\s*\w+)*\s*\.\s*|(?<![\w.@]))(?:{types})\s*\.\s*(?:{members})\b";

    // A constructed or declared variable, parameter, field or property of one of the types.
    private static string Typed(string types) =>
        $@"\bnew\s+(?:System(?:\s*\.\s*\w+)*\s*\.\s*)?(?:{types})\b|(?<![\w.@])(?:{types})\s*\??\s+@?[\p{{L}}_]\w*\s*[=;,){{]";

    // The rest of a qualified name, so a use names the member it reaches, not only its namespace.
    private const string QualifiedRest = @"(?:\s*\.\s*\w+)*";

    private const string IoTypes = "FileInfo|DirectoryInfo|DriveInfo|FileSystemWatcher|Stream|FileStream|MemoryStream|BufferedStream"
        + "|StreamReader|StreamWriter|StringReader|StringWriter|TextReader|TextWriter|BinaryReader|BinaryWriter";
    private const string NetTypes = "HttpClient|HttpRequestMessage|HttpResponseMessage|HttpContent|HttpMessageHandler|Socket|TcpClient|UdpClient|WebClient";

    public static readonly IReadOnlyDictionary<string, Regex> Patterns = new Dictionary<string, Regex>(StringComparer.Ordinal)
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

    private static readonly Regex Whitespace = new(@"\s+");
    private static readonly Regex SpacedDot = new(@"\s*\.\s*");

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
        // Each row is one occurrence; a match takes the first row still left for its pattern, file and use.
        if (rules.Rows.FirstOrDefault(r => r.Fields.Length < 3 || !Patterns.ContainsKey(r.Fields[0])) is { } odd)
            throw rules.Error(rules.At(odd), $"expected \"<pattern> <file> <use>\" with a known pattern: {odd.Text}");
        var left = rules.Rows.ToList();
        foreach (var (path, tree) in repo.Sources(CoreLayoutAnalyzer.Core))
        {
            var code = CSharpText.MaskKeepingHoles(tree.GetText(context.CancellationToken).ToString());
            foreach (var pattern in Patterns)
                foreach (Match m in pattern.Value.Matches(code))
                {
                    var use = Use(m.Value);
                    var row = left.FindIndex(r => r.Fields[0] == pattern.Key && r.Fields[1] == path && Use(r.Fields.Skip(2)) == use);
                    if (row >= 0) left.RemoveAt(row);
                    else context.At(Rule, Report.At(tree, m.Index), $"{path}: {pattern.Key} {use}, not listed in {RuleFileName}");
                }
        }
        foreach (var row in left)
            context.At(Rule, rules.At(row), $"{row.Fields[1]}: {row.Fields[0]} {Use(row.Fields.Skip(2))}, listed but not used: remove its row");
    }

    public static string Use(string match) => Whitespace.Replace(SpacedDot.Replace(match, "."), " ");

    private static string Use(IEnumerable<string> fields) => string.Join(" ", fields);
}
