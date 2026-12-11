using System.Collections.Immutable;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Aml.Analyzers;

/// <summary>
/// AML0021: a file uses only the SQL statements of the module it owns (Rules/sql-modules.txt). A use is a string literal (plain,
/// verbatim, raw or UTF-8) or an interpolated string without holes whose text is a statement id of the catalog; a key built from
/// a module's prefix ("Job." or $"Job.{x}") and a key kept in a field another file can read fail anywhere under src/. Not seen:
/// a key assembled otherwise (from characters, by a concatenation not starting with the prefix, from configuration). The
/// catalog is read as an additional file in every project under src/ (Directory.Build.props). A row's file is checked in its
/// project (missing, or using no statement), its module in Aml.Core.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SqlModulesAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0021";
    public const string RuleFileName = "sql-modules.txt";
    public const string Catalog = "src/Aml.Infra/Persistence/Sql/Sql.sqlite.xml";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "SQL statements of the owned module only");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
    }

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        if (!repo.IsProduct) return;
        var rules = repo.Rules(RuleFileName);
        rules.AllFields(2);
        rules.Distinct(rules.Rows, r => r.Fields[0]);
        var (modules, statements) = Statements(repo, context.CancellationToken);
        var compiled = repo.Sources(repo.Project).Select(s => s.Path).ToImmutableHashSet();
        foreach (var row in rules.Rows.Where(r => repo.Missing(r.Fields[0], compiled)))
            context.At(Rule, rules.At(row), $"{RuleFileName}: {row.Fields[0]}: no such file: update its row");
        foreach (var row in rules.Rows.Where(r => repo.IsCore && !modules.Contains(r.Fields[1])))
            context.At(Rule, rules.At(row), $"{RuleFileName}: {row.Fields[1]} is no module of {Catalog}");
        var owners = rules.Rows.ToDictionary(r => r.Fields[0], r => r.Fields[1], StringComparer.Ordinal);
        var strings = repo.Sources(repo.Project).SelectMany(s => s.Tree.GetRoot(context.CancellationToken).DescendantNodes()
            .Select(n => (s.Path, s.Tree, Node: n, Text: Text(n))).Where(x => x.Text is not null)).ToList();
        var uses = strings.Where(x => x.Text!.Value.Whole && statements.Contains(x.Text.Value.Value)).ToList();
        foreach (var (path, tree, node, text) in strings)
            if (Finding(path, node, text!.Value, modules, statements, owners) is { } message)
                context.At(Rule, Report.At(tree, node.SpanStart), message);
        var users = uses.Select(u => u.Path).ToImmutableHashSet();
        foreach (var row in rules.Rows.Where(r => compiled.Contains(r.Fields[0]) && !users.Contains(r.Fields[0])))
            context.At(Rule, rules.At(row), $"{row.Fields[0]} uses no SQL statement: remove its row");
    }

    /// <summary>A string's text known at compile time, whole, or only up to its first hole.</summary>
    private static (string Value, bool Whole)? Text(SyntaxNode node) => node switch
    {
        LiteralExpressionSyntax l when l.IsKind(SyntaxKind.StringLiteralExpression) || l.IsKind(SyntaxKind.Utf8StringLiteralExpression) => (l.Token.ValueText, true),
        InterpolatedStringExpressionSyntax i => (string.Concat(i.Contents.TakeWhile(c => c is InterpolatedStringTextSyntax)
            .Select(c => ((InterpolatedStringTextSyntax)c).TextToken.ValueText)), i.Contents.All(c => c is InterpolatedStringTextSyntax)),
        _ => null,
    };

    private static string? Finding(string path, SyntaxNode node, (string Value, bool Whole) text, ImmutableHashSet<string> modules,
        ImmutableHashSet<string> statements, Dictionary<string, string> owners)
    {
        if (modules.FirstOrDefault(m => text.Whole ? text.Value == m + "." : text.Value.StartsWith(m + ".", StringComparison.Ordinal)) is { } built)
            return $"{path} builds a key of module {built} from \"{text.Value}\": a statement is named whole, as one literal";
        return text.Whole && statements.Contains(text.Value) ? Wrong(path, node, text.Value, owners) : null;
    }

    private static string? Wrong(string path, SyntaxNode node, string key, Dictionary<string, string> owners)
    {
        var module = key.Substring(0, key.IndexOf('.'));
        if (node.FirstAncestorOrSelf<MemberDeclarationSyntax>() is FieldDeclarationSyntax field
            && field.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword) || m.IsKind(SyntaxKind.InternalKeyword) || m.IsKind(SyntaxKind.ProtectedKeyword)))
            return $"{path} keeps {key} in a field another file can read: a statement's key stays in the file that owns it";
        if (!owners.TryGetValue(path, out var owned))
            return $"{path} uses the SQL statement {key} but is not in {RuleFileName}: add its row with the module it owns";
        return module == owned ? null : $"{path} uses {key}, a statement of module {module}: it may use only module {owned}'s statements";
    }

    private static (ImmutableHashSet<string> Modules, ImmutableHashSet<string> Statements) Statements(Repository repo, CancellationToken ct)
    {
        if (repo.Files(Catalog, "").FirstOrDefault() is not { File: { } file } || file.GetText(ct) is not { } text)
            throw new RuleDataException(Location.None, $"{Catalog} is required as an additional file (Directory.Build.props)");
        var elements = Parse(file, text).Descendants().ToList();
        return (Attributes(elements, "module", "name"), Attributes(elements, "statement", "id"));
    }

    private static XDocument Parse(AdditionalText file, SourceText text)
    {
        try { return XDocument.Parse(text.ToString()); }
        catch (XmlException e)
        {
            var at = e.LineNumber > 0 && e.LineNumber <= text.Lines.Count ? text.Lines[e.LineNumber - 1].Start : 0;
            throw new RuleDataException(Report.At(file, text, at), $"{Catalog}: not read as XML: {e.Message}");
        }
    }

    private static ImmutableHashSet<string> Attributes(IEnumerable<XElement> elements, string element, string attribute) =>
        elements.Where(e => e.Name.LocalName == element).Select(e => (string?)e.Attribute(attribute)).OfType<string>().ToImmutableHashSet(StringComparer.Ordinal);
}
