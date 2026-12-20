using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0003: the namespaces of each project under src/ form one order (Rules/&lt;project&gt;-namespace-order.txt,
/// poc-delivery-plan.md#namespace-order; a host's composition root, in no namespace, is outside it): every namespace under the
/// project's root is listed once and the root holds no type, and each file uses only the namespaces before its own, by a using, a qualified name
/// (Aml.Core.X.Type, Core.X.Type, or X.Type relative to the file's namespace or any namespace enclosing it), or, in a nested namespace, a type of its parent named
/// without either; the forbid rows keep apart pairs the order allows, each side with the namespaces nested under it; project &lt;Using&gt; items name no namespace under the root.
/// Read over the text with comments and literals masked and identifier escapes decoded.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CoreNamespaceOrderAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0003";
    public const string RuleFileName = "core-namespace-order.txt";
    public const string ServicesRuleFileName = "services-namespace-order.txt";
    public const string InfraRuleFileName = "infra-namespace-order.txt";
    public const string ContractsRuleFileName = "contracts-namespace-order.txt";
    public const string HostingRuleFileName = "hosting-namespace-order.txt";
    public const string ApiRuleFileName = "api-namespace-order.txt";
    public const string PlatformRuleFileName = "platform-namespace-order.txt";
    private static readonly (string Project, string Root, string RuleFile)[] Ordered =
        [(CoreLayoutAnalyzer.Core, "Core", RuleFileName), (CoreLayoutAnalyzer.Contracts, "Contracts", ContractsRuleFileName),
         (CoreLayoutAnalyzer.Services, "Services", ServicesRuleFileName), (CoreLayoutAnalyzer.Infra, "Infra", InfraRuleFileName),
         (CoreLayoutAnalyzer.Hosting, "Hosting", HostingRuleFileName), (CoreLayoutAnalyzer.Api, "Api", ApiRuleFileName),
         (CoreLayoutAnalyzer.Platform, "Platform", PlatformRuleFileName)];
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Namespace order");
    private static readonly Regex UnicodeEscape = new(@"\\(?:u|U0000)([0-9A-Fa-f]{4})");
    private static readonly Regex NamespaceToken = new(@"(?<![^\r\n])[ \t]*#[ \t]*(?<branch>if|elif|else|endif)\b[^\r\n]*|"
        + @"\bnamespace\s+(?<name>@?[\p{L}_]\w*(?:\s*\.\s*@?[\p{L}_]\w*)*)\s*(?<end>[;{])|[{}]");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
    }

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        if (Ordered.Where(o => o.Project == repo.Project).Select(o => (o.Root, o.RuleFile)).FirstOrDefault() is not ({ } root, { } ruleFile)) return;
        var rules = repo.Rules(ruleFile);
        var data = Data.Read(rules);
        var sources = repo.Sources(repo.Project)
            .Select(f => Source.Read(f.Path, f.Tree, f.Tree.GetText(context.CancellationToken).ToString())).ToList();
        foreach (var (location, message) in Listed(context.Compilation, rules, ruleFile, root, data)
            .Concat(Violations(sources, root, data, TypeNames(context.Compilation)))
            .Concat(ProjectUsings(repo, root, context.CancellationToken)))
            context.At(Rule, location, message);
        foreach (var (row, file, text) in data.AllowRows.Where(a => !data.Used.Contains((a.File, a.Text))))
            context.At(Rule, rules.At(row), $"{ruleFile}: allowed {text} in {file} is no longer found: remove its row");
        foreach (var (row, name) in data.ForbidRows.Where(f => !data.Names.Contains(f.Source) || !data.Names.Contains(f.Forbidden)).Select(f => (f.Row, f.Source)))
            context.At(Rule, rules.At(row), $"{ruleFile}: a forbid row names a namespace not in the order: {row.Text}");
    }

    public sealed class Data
    {
        public List<(RuleRow Row, string Name)> Order { get; } = [];
        public List<(RuleRow Row, string File, string Text)> AllowRows { get; } = [];
        public List<(RuleRow Row, string Source, string Forbidden)> ForbidRows { get; } = [];
        public HashSet<(string File, string Text)> Used { get; } = [];

        public HashSet<(string File, string Text)> Allowed => [.. AllowRows.Select(a => (a.File, a.Text))];
        public IEnumerable<(string Source, string Forbidden)> Forbidden => ForbidRows.Select(f => (f.Source, f.Forbidden));
        public string[] Names => Order.Select(o => o.Name).ToArray();

        public static Data Read(RuleFile rules)
        {
            var data = new Data();
            foreach (var row in rules.Rows)
            {
                var key = row.Fields[0];
                if (key is "allow" or "forbid")
                {
                    var fields = rules.Fields(row, 3);
                    if (key == "allow") data.AllowRows.Add((row, fields[1], fields[2]));
                    else data.ForbidRows.Add((row, fields[1], fields[2]));
                }
                else data.Order.Add((row, rules.Fields(row, 1)[0]));
            }
            return data;
        }
    }

    // Every namespace under the root with a type is listed, and listed once; the root itself, seen from every file, holds none.
    private static IEnumerable<(Location, string)> Listed(Compilation compilation, RuleFile rules, string ruleFile, string root, Data data)
    {
        var prefix = $"Aml.{root}.";
        var namespaces = Namespaces(compilation.Assembly.GlobalNamespace).Select(n => (Name: n.ToDisplayString(), Namespace: n)).ToList();
        var declared = namespaces
            .Where(n => n.Name.StartsWith(prefix, StringComparison.Ordinal))
            .ToDictionary(n => n.Name.Substring(prefix.Length), n => n.Namespace);
        foreach (var type in namespaces.Where(n => n.Name == $"Aml.{root}").SelectMany(n => n.Namespace.GetTypeMembers()))
            yield return (type.Locations.First(), $"{type.Name} is a type of Aml.{root} itself: place it in a namespace of {ruleFile}");
        foreach (var name in declared.Keys.Where(n => !data.Names.Contains(n)).OrderBy(n => n, StringComparer.Ordinal))
            yield return (declared[name].GetTypeMembers().First().Locations.First(), $"Aml.{root}.{name} is not in {ruleFile}: place it in the order");
        foreach (var (row, name) in data.Order.Where(o => !declared.ContainsKey(o.Name)))
            yield return (rules.At(row), $"{ruleFile} lists {name}, which no type of Aml.{root} declares");
        foreach (var group in data.Order.GroupBy(o => o.Name).Where(g => g.Count() > 1))
            yield return (rules.At(group.Last().Row), $"{ruleFile} lists {group.Key} {group.Count()} times");
    }

    private static IEnumerable<INamespaceSymbol> Namespaces(INamespaceSymbol root) =>
        root.GetNamespaceMembers().SelectMany(n => Namespaces(n).Prepend(n)).Where(n => n.GetTypeMembers().Length > 0);

    // The simple names of the top-level types of each namespace, as a nested namespace sees its parent's.
    private static ILookup<string, string> TypeNames(Compilation compilation) =>
        Namespaces(compilation.Assembly.GlobalNamespace)
            .SelectMany(n => n.GetTypeMembers().Where(t => !t.IsFileLocal).Select(t => (Namespace: n.ToDisplayString(), t.Name)))
            .ToLookup(t => t.Namespace, t => Regex.Escape(t.Name));

    public static IEnumerable<(Location, string)> Violations(IReadOnlyList<Source> sources, string root, Data data, ILookup<string, string> typeNames)
    {
        var order = data.Names;
        var allowed = data.Allowed;
        return order.SelectMany((source, i) => References(sources, root, order, source, order.Skip(i + 1), allowed, data.Used))
            .Concat(ParentLookups(sources, root, order, typeNames))
            .Concat(ForbiddenPairs(order, data.Forbidden).SelectMany(p => References(sources, root, order, p.Source, [p.Forbidden], allowed, data.Used)));
    }

    public static IEnumerable<(string Source, string Forbidden)> ForbiddenPairs(string[] order, IEnumerable<(string Source, string Forbidden)> rows) =>
        rows.SelectMany(r => Nested(order, r.Source).SelectMany(s => Nested(order, r.Forbidden).Select(f => (s, f)))).Distinct();

    private static IEnumerable<string> Nested(string[] order, string name) =>
        order.Where(n => n == name || n.StartsWith(name + ".", StringComparison.Ordinal));

    private static IEnumerable<(Location, string)> References(IReadOnlyList<Source> sources, string root, string[] order, string source,
        IEnumerable<string> forbidden, HashSet<(string File, string Text)> allowed, HashSet<(string File, string Text)> used)
    {
        const string import = @"\busing\s+(?:(?:static|unsafe)\s+)*(?:@?\w+\s*=\s*)?";
        const string member = @"\s*\.(?:\s*@?[\p{L}_]\w*)?";
        var parts = source.Split('.');
        var enclosing = Enumerable.Range(0, parts.Length + 1).Select(i => string.Join(".", parts.Take(i)) + ".").ToList();
        var patterns = forbidden.Select(name =>
        {
            // Aml.Core.Cases.Conditions is its own namespace, not a reference to Aml.Core.Cases.
            var children = order.Where(n => n.StartsWith(name + ".", StringComparison.Ordinal)).Select(n => Qualified(n.Substring(name.Length + 1))).ToList();
            var notChild = children.Count == 0 ? "" : $@"(?!\s*\.\s*(?:{string.Join("|", children)})\b)";
            // Aml.<root>.X, global::Aml.<root>.X, or <root>.X, which inside any Aml.* namespace resolves to Aml.<root>.X.
            var absolute = $@"(?:\bglobal\s*::\s*@?Aml\s*\.\s*|(?<![\p{{L}}\p{{Nd}}_.@:])(?:@?Aml\s*\.\s*)?){Qualified($"{root}.{name}")}{notChild}";
            var relative = string.Join("|", enclosing.Where(e => e == "." || name.StartsWith(e, StringComparison.Ordinal))
                .Select(e => Qualified(e == "." ? name : name.Substring(e.Length))));
            return (Name: name, Pattern: new Regex($@"(?<global>\bglobal\s+)?{import}{absolute}(?:\s*;|{member})|{absolute}{member}|"
                + $@"(?<relative>(?<![\p{{L}}\p{{Nd}}_.@])(?:{relative}){notChild}{member})"));
        }).ToList();
        foreach (var file in sources)
        {
            var inSource = file.Namespaces.Contains($"Aml.{root}.{source}");
            if (!inSource && file.Code.IndexOf("global", StringComparison.Ordinal) < 0) continue;
            foreach (var (name, pattern) in patterns)
                foreach (Match match in pattern.Matches(file.Code))
                {
                    if (!inSource && !match.Groups["global"].Success) continue;
                    var start = file.OriginalIndex(match.Index);
                    var matched = file.Text.Substring(start, file.OriginalIndex(match.Index + match.Length) - start).Trim();
                    if (match.Groups["relative"].Success && allowed.Contains((file.Path, matched)))
                    {
                        used.Add((file.Path, matched));
                        continue;
                    }
                    yield return (file.At(start), $"{file.Path}: Aml.{root}.{source} may not use Aml.{root}.{name}: {matched}");
                }
        }
    }

    // A nested namespace sees its parent's types by their simple names; where the parent comes later, naming one is a reference.
    private static IEnumerable<(Location, string)> ParentLookups(IReadOnlyList<Source> sources, string root, string[] order, ILookup<string, string> typeNames)
    {
        for (var i = 0; i < order.Length; i++)
        {
            var nested = order[i];
            var dot = nested.LastIndexOf('.');
            if (dot < 0 || Array.IndexOf(order, nested.Substring(0, dot)) < i) continue;
            var parent = nested.Substring(0, dot);
            var names = new Regex($@"(?<![\w.@])(?:{string.Join("|", typeNames[$"Aml.{root}.{parent}"].Distinct())})\b");
            foreach (var file in sources.Where(f => f.Namespaces.Contains($"Aml.{root}.{nested}")))
                foreach (Match m in names.Matches(file.Code))
                    yield return (file.At(file.OriginalIndex(m.Index)), $"{file.Path}: Aml.{root}.{nested} may not use Aml.{root}.{parent}: {m.Value}");
        }
    }

    // Project <Using> items, in the project file and the Directory.Build.props files that apply to it, may not name Aml.<root>.*.
    private static IEnumerable<(Location, string)> ProjectUsings(Repository repo, string root, System.Threading.CancellationToken cancellationToken)
    {
        var files = repo.Files($"{repo.Project}Aml.{root}.csproj", "")
            .Concat(repo.Files("", "Directory.Build.props").Where(f => repo.Project.StartsWith(f.Path.Substring(0, f.Path.Length - "Directory.Build.props".Length), StringComparison.Ordinal)));
        foreach (var (path, file) in files)
        {
            if (file.GetText(cancellationToken) is not { } text) continue;
            foreach (var item in XDocument.Parse(text.ToString(), LoadOptions.SetLineInfo).Descendants().Where(IsUsingItem))
                if (item.Attribute("Include")?.Value.Split(';').Select(n => n.Trim()).Any(n => Regex.IsMatch(n, $@"^(?:global::)?Aml\.{root}\.")) == true)
                {
                    var line = ((IXmlLineInfo)item).LineNumber - 1;
                    var span = text.Lines[line].Span;
                    yield return (Location.Create(file.Path, span, text.Lines.GetLinePositionSpan(span)), $"{path}: {item.ToString(SaveOptions.DisableFormatting)}");
                }
        }
    }

    private static bool IsUsingItem(XElement e) =>
        e.Name.LocalName == "Using" && e.Parent?.Name.LocalName == "ItemGroup"
        && e.Parent.Ancestors().All(p => p.Name.LocalName is "Project" or "Choose" or "When" or "Otherwise" or "Target");

    private static string Qualified(string name) => "@?" + name.Replace(".", @"\s*\.\s*@?");

    /// <summary>A file of an ordered project: its text, its code with comments and literals masked and identifier escapes decoded, and the namespaces it declares.</summary>
    public sealed class Source
    {
        private readonly SyntaxTree? _tree;
        private readonly List<(int At, int Extra)> _escapes = [];

        private Source(string path, SyntaxTree? tree, string text)
        {
            Path = path;
            _tree = tree;
            Text = text;
            Code = UnicodeEscape.Replace(CSharpText.Mask(text), m =>
            {
                var c = (char)Convert.ToInt32(m.Groups[1].Value, 16);
                if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_')) return m.Value;
                _escapes.Add((m.Index, m.Length - 1));
                return c.ToString(CultureInfo.InvariantCulture);
            });
            Namespaces = Declared(Code);
        }

        public string Path { get; }
        public string Text { get; }
        public string Code { get; }
        public HashSet<string> Namespaces { get; }

        public static Source Read(string path, SyntaxTree? tree, string text) => new(path, tree, text);

        public int OriginalIndex(int index) => _escapes.Aggregate(index, (i, e) => e.At < i ? i + e.Extra : i);

        public Location At(int index) => _tree is null ? Location.None : Report.At(_tree, index);
    }

    // Every namespace a file declares, nested ones by their full name; every #if branch is read.
    private static HashSet<string> Declared(string code)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var scopes = new Stack<(int Depth, string Name)>();
        var branches = new Stack<(int Depth, (int Depth, string Name)[] Scopes)>();
        var depth = 0;
        foreach (Match token in NamespaceToken.Matches(code))
        {
            var branch = token.Groups["branch"].Value;
            if (branch == "if") { branches.Push((depth, scopes.Reverse().ToArray())); continue; }
            if (branch is "else" or "elif") { (depth, var saved) = branches.Peek(); scopes = new(saved); continue; }
            if (branch == "endif") { branches.Pop(); continue; }
            if (token.Value == "{") { depth++; continue; }
            if (token.Value == "}") { if (scopes.Count > 0 && scopes.Peek().Depth == depth) scopes.Pop(); depth--; continue; }
            var name = (scopes.Count > 0 ? scopes.Peek().Name + "." : "") + Regex.Replace(token.Groups["name"].Value, @"[\s@]", "");
            names.Add(name);
            if (token.Groups["end"].Value == "{") scopes.Push((++depth, name));
        }
        return names;
    }
}
