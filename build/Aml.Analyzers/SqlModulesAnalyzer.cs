using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SqlModulesAnalyzer() : RepositoryAnalyzer("AML0021", "SQL statements of the owned module only")
{
    public const string RuleFileName = "sql-modules.txt";
    public const string Catalog = "src/Aml.Infra/Persistence/Sql/Sql.sqlite.xml";

    protected override IEnumerable<Finding> Findings(Repository repo)
    {
        if (!repo.IsProduct) return [];
        var rules = repo.Rules(RuleFileName);
        rules.Distinct(rules.Rows);
        var owners = rules.Rows.ToDictionary(r => r.Fields[0], r => rules.Fields(r, 2)[1], StringComparer.Ordinal);
        var catalog = new SqlCatalog(repo);
        var literals = repo.Sources().SelectMany(s => s.Tree.GetRoot(repo.Cancellation).DescendantNodes().Select(n => SqlText.Of(s.Path, n)).OfType<SqlText>()).ToList();
        var broken = from literal in literals
                     let problem = catalog.Problem(literal, owners)
                     where problem is not null
                     select (Place.Of(literal.Node.SyntaxTree, literal.Node.SpanStart), problem);
        var rows = from row in rules.Rows
                   let problem = RowProblem(repo, row.Fields[0], file => literals.Any(l => l.Path == file && catalog.IsStatement(l)))
                   where problem is not null
                   select (rules.At(row), problem);
        var modules = rules.Rows.Where(r => repo.IsCore && !catalog.Modules.Contains(r.Fields[1]))
            .Select(r => (rules.At(r), $"{RuleFileName}: {r.Fields[1]} is no module of {Catalog}"));
        return broken.Concat(rows).Concat(modules);
    }

    private static string? RowProblem(Repository repo, string file, Func<string, bool> usesStatement)
    {
        if (repo.Missing(file)) return $"{RuleFileName}: {file}: no such file: update its row";
        return repo.InProject(file) && !usesStatement(file) ? $"{file} uses no SQL statement: remove its row" : null;
    }
}

internal sealed class SqlText(string path, SyntaxNode node, (string Value, bool IsWhole) text)
{
    public string Path { get; } = path;
    public SyntaxNode Node { get; } = node;
    public string Value { get; } = text.Value;
    public bool IsWhole { get; } = text.IsWhole;

    public bool IsShared => Node.FirstAncestorOrSelf<MemberDeclarationSyntax>() is FieldDeclarationSyntax declaration
        && declaration.Modifiers.Any(m => m.Kind() is SyntaxKind.PublicKeyword or SyntaxKind.InternalKeyword or SyntaxKind.ProtectedKeyword);

    public static SqlText? Of(string path, SyntaxNode node) => node switch
    {
        LiteralExpressionSyntax l when l.Kind() is SyntaxKind.StringLiteralExpression or SyntaxKind.Utf8StringLiteralExpression => new(path, node, (l.Token.ValueText, true)),
        InterpolatedStringExpressionSyntax i => new(path, node, (string.Concat(i.Contents.TakeWhile(c => c is InterpolatedStringTextSyntax)
            .Select(c => ((InterpolatedStringTextSyntax)c).TextToken.ValueText)), i.Contents.All(c => c is InterpolatedStringTextSyntax))),
        _ => null,
    };
}

internal sealed class SqlCatalog
{
    private readonly HashSet<string> _statements;

    public SqlCatalog(Repository repo)
    {
        if (repo.Files(SqlModulesAnalyzer.Catalog, "").FirstOrDefault().File is not { } file)
            throw new RuleDataException(Location.None, $"{SqlModulesAnalyzer.Catalog} is required as an additional file (Directory.Build.props)");
        var elements = Parse(file, repo.Cancellation).Descendants().ToLookup(e => e.Name.LocalName);
        Modules = [.. elements["module"].Select(e => (string?)e.Attribute("name")).OfType<string>()];
        _statements = [.. elements["statement"].Select(e => (string?)e.Attribute("id")).OfType<string>()];
    }

    public HashSet<string> Modules { get; }

    public bool IsStatement(SqlText text) => text.IsWhole && _statements.Contains(text.Value);

    public string? Problem(SqlText text, IReadOnlyDictionary<string, string> owners)
    {
        if (Modules.FirstOrDefault(m => text.IsWhole ? text.Value == m + "." : text.Value.StartsWith(m + ".", StringComparison.Ordinal)) is { } built)
            return $"{text.Path} builds a key of module {built} from \"{text.Value}\": a statement is named whole, as one literal";
        if (!IsStatement(text)) return null;
        if (text.IsShared) return $"{text.Path} keeps {text.Value} in a field another file can read: a statement's key stays in the file that owns it";
        if (!owners.TryGetValue(text.Path, out var owned))
            return $"{text.Path} uses the SQL statement {text.Value} but is not in {SqlModulesAnalyzer.RuleFileName}: add its row with the module it owns";
        var module = text.Value.Substring(0, text.Value.IndexOf('.'));
        return module == owned ? null : $"{text.Path} uses {text.Value}, a statement of module {module}: it may use only module {owned}'s statements";
    }

    private static XDocument Parse(AdditionalText file, CancellationToken cancellationToken)
    {
        var text = file.GetText(cancellationToken)!;
        try { return XDocument.Parse(text.ToString()); }
        catch (XmlException e)
        {
            throw new RuleDataException(Place.OfLine(file, text, Math.Max(1, Math.Min(e.LineNumber, text.Lines.Count))), $"{SqlModulesAnalyzer.Catalog}: not read as XML: {e.Message}");
        }
    }
}
