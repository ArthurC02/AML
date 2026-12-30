#:package Microsoft.CodeAnalysis.CSharp
#:property PublishAot=false
#:property TreatWarningsAsErrors=false
#:property RestorePackagesWithLockFile=false
#:property RunAnalyzers=false

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

string[] contexts = ["SharedKernel", "PartiesAndLists", "PublicTextReading", "Search", "IdentityAdjudication", "Cases"];
const int SmallFile = 25;

var src = Path.GetFullPath("src");
var separator = Path.DirectorySeparatorChar;
var sources = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
    .Where(f => !f.Contains($"{separator}bin{separator}") && (!f.Contains($"{separator}obj{separator}") || f.EndsWith("GlobalUsings.g.cs", StringComparison.Ordinal)))
    .Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview), f)).ToList();
var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
var web = Directory.GetDirectories(Path.Combine(runtime, "..", "..", "Microsoft.AspNetCore.App"), "10.*").Max()!;
var built = Directory.GetFiles(Path.Combine(src, "Aml.Api", "bin", "Debug", "net10.0"), "*.dll").Concat(Directory.GetFiles(Path.Combine(src, "Aml.Platform", "bin", "Debug", "net10.0"), "*.dll"));
var libraries = new[] { runtime, web }.SelectMany(folder => Directory.GetFiles(folder, "*.dll")).Concat(built)
    .Where(f => !Path.GetFileName(f).StartsWith("Aml.", StringComparison.Ordinal) && IsManaged(f)).DistinctBy(Path.GetFileName);
var compilation = CSharpCompilation.Create("all", sources, libraries.Select(f => MetadataReference.CreateFromFile(f)), new CSharpCompilationOptions(OutputKind.ConsoleApplication, allowUnsafe: true));

var own = sources.Where(tree => !tree.FilePath.Contains($"{separator}obj{separator}")).ToList();
if (args is ["again", .. var since])
{
    WrittenAgain(since is [var commit] ? ChangedSince(commit) : null);
    return;
}

var uses = own.AsParallel().SelectMany(UsesIn).Distinct().ToList();
var types = uses.SelectMany(use => new[] { use.From, use.To }).Distinct(SymbolEqualityComparer.Default).Cast<INamedTypeSymbol>().ToList();
var known = uses.Where(use => ContextOf(use.From) is not null && ContextOf(use.To) is not null).ToList();

if (args is [var from, var to]) Between(from, to);
else Summary();

void Summary()
{
    Console.WriteLine($"{"Context",-22}{"types",6}{"inside",8}{"to others",10}{"cohesion",10}{"needs",7}{"offers",8}");
    foreach (var context in contexts.Skip(1))
    {
        var inside = known.Count(use => ContextOf(use.From) == context && ContextOf(use.To) == context);
        var outside = known.Where(use => ContextOf(use.From) == context && ContextOf(use.To) is { } other && other != context && other != contexts[0]).ToList();
        var offers = known.Where(use => ContextOf(use.To) == context && ContextOf(use.From) != context).Select(use => use.To).Distinct(SymbolEqualityComparer.Default).Count();
        Console.WriteLine($"{context,-22}{types.Count(type => ContextOf(type) == context),6}{inside,8}{outside.Count,10}{(double)inside / (inside + outside.Count),10:P0}"
            + $"{outside.Select(use => use.To).Distinct(SymbolEqualityComparer.Default).Count(),7}{offers,8}");
    }
    Console.WriteLine();
    foreach (var pair in known.GroupBy(use => (From: ContextOf(use.From)!, To: ContextOf(use.To)!)).Where(pair => pair.Key.From != pair.Key.To && pair.Key.To != contexts[0]).OrderByDescending(pair => pair.Count()))
        Console.WriteLine($"{pair.Key.From} -> {pair.Key.To}: {pair.Select(use => use.To).Distinct(SymbolEqualityComparer.Default).Count()} types, {pair.Count()} uses");
    var small = types.Where(type => LinesOf(type) <= SmallFile).Select(type => (Type: type, Users: uses.Where(use => SymbolEqualityComparer.Default.Equals(use.To, type)).Select(use => use.From).Distinct(SymbolEqualityComparer.Default).ToList()))
        .Where(type => type.Users.Count == 1).OrderBy(type => Name(type.Type), StringComparer.Ordinal).ToList();
    Console.WriteLine($"\n{small.Count} types in a file of at most {SmallFile} lines, used by one other type:");
    foreach (var (type, users) in small) Console.WriteLine($"  {Name(type)} <- {Name((INamedTypeSymbol)users[0]!)}");
}

void Between(string first, string second)
{
    foreach (var type in known.Where(use => ContextOf(use.From) == first && ContextOf(use.To) == second).GroupBy(use => use.To, SymbolEqualityComparer.Default).OrderByDescending(type => type.Count()))
        Console.WriteLine($"{type.Count(),3} {Name((INamedTypeSymbol)type.Key!)}: {string.Join(", ", type.Select(use => use.From.Name).Order(StringComparer.Ordinal))}");
}

IEnumerable<(INamedTypeSymbol From, INamedTypeSymbol To)> UsesIn(SyntaxTree tree)
{
    var model = compilation.GetSemanticModel(tree);
    foreach (var name in tree.GetRoot().DescendantNodes().OfType<SimpleNameSyntax>())
    {
        if (name.Ancestors().OfType<BaseTypeDeclarationSyntax>().LastOrDefault() is not { } within || model.GetDeclaredSymbol(within) is not { } user) continue;
        var symbol = model.GetSymbolInfo(name) is var info && info.Symbol is { } exact ? exact : info.CandidateSymbols.FirstOrDefault();
        var used = Outermost(symbol as INamedTypeSymbol ?? symbol?.ContainingType);
        if (used?.Locations.Any(location => location.IsInSource) == true && !SymbolEqualityComparer.Default.Equals(used, user)) yield return (user, used);
    }
}

static INamedTypeSymbol? Outermost(INamedTypeSymbol? type) => type?.ContainingType is { } outer ? Outermost(outer) : type?.OriginalDefinition;

string? ContextOf(ISymbol type) => type.ContainingNamespace.ToDisplayString().Split('.') is [_, _, var context, ..] && contexts.Contains(context) ? context : null;

static string Name(ISymbol type) => type.ToDisplayString().Replace("Aml.", "", StringComparison.Ordinal);

static int LinesOf(INamedTypeSymbol type) => type.DeclaringSyntaxReferences.Max(at => at.SyntaxTree.GetText().Lines.Count);

static bool IsManaged(string file)
{
    try { return System.Reflection.AssemblyName.GetAssemblyName(file) is not null; }
    catch (BadImageFormatException) { return false; }
}

HashSet<string> ChangedSince(string commit)
{
    using var git = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", ["diff", "--name-only", "--relative", commit, "--", "src"]) { RedirectStandardOutput = true })!;
    var changed = git.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
    git.WaitForExit();
    return git.ExitCode == 0 ? changed : throw new ArgumentException($"git knows no commit {commit}");
}

void WrittenAgain(HashSet<string>? changed)
{
    var code = new Expressions(own.ToDictionary(tree => tree, tree => compilation.GetSemanticModel(tree)));
    var expressions = own.AsParallel().SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<ExpressionSyntax>())
        .Where(e => e is not (TypeSyntax or LiteralExpressionSyntax or ParenthesizedExpressionSyntax) && Expressions.Weight(e) >= 2).ToList();
    var byKey = expressions.AsParallel().ToLookup(code.Key);

    var functions = from tree in own.AsParallel()
                    from member in tree.GetRoot().DescendantNodes().OfType<MemberDeclarationSyntax>()
                    let body = Expressions.BodyOf(member)
                    where body is not null && Expressions.Weight(body) >= 2
                    from written in byKey[code.Key(body)]
                    where !(written.SyntaxTree == tree && member.Span.Contains(written.Span)) && code.Fits(body, written)
                    select (Weight: Expressions.Weight(body), Places: new SyntaxNode[] { member, written });
    Print("An existing function written out again", functions);

    var repeated = expressions.AsParallel().Where(e => Expressions.Weight(e) >= 4).GroupBy(code.WithoutNames).Where(same => same.Select(MemberOf).Distinct().Count() > 1)
        .Select(same => (Weight: Expressions.Weight(same.First()), Places: same.ToArray<SyntaxNode>())).ToList();
    var parts = repeated.SelectMany(r => r.Places).ToHashSet();
    Print("The same expression in two members", repeated.Where(r => !r.Places.All(place => place.Ancestors().Any(parts.Contains))));

    Print("The same constant under two names", own.SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>())
        .Where(v => v is { Initializer: not null, Parent: VariableDeclarationSyntax { Parent: FieldDeclarationSyntax } declared } && declared.Type.ToString() is "int" or "long" or "float" or "double" or "string" or "TimeSpan")
        .GroupBy(v => ((VariableDeclarationSyntax)v.Parent!).Type + " " + v.Initializer!.Value).Where(same => same.Count() > 1).Select(same => (1, same.ToArray<SyntaxNode>())));

    void Print(string title, IEnumerable<(int Weight, SyntaxNode[] Places)> found)
    {
        var rows = found.Where(row => changed is null || row.Places.Any(place => changed.Contains(place.SyntaxTree.FilePath)))
            .OrderByDescending(row => row.Weight * row.Places.Length).ThenBy(row => At(row.Places[0]), StringComparer.Ordinal).ToList();
        Console.WriteLine($"\n{title}: {rows.Count}");
        foreach (var (_, places) in rows)
            Console.WriteLine($"  {string.Join(" | ", places.Select(At).Distinct().Take(6))} :: {string.Join(' ', places[^1].ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}");
    }

    SyntaxNode? MemberOf(SyntaxNode node) => node.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().FirstOrDefault();
    string At(SyntaxNode node) => $"{Path.GetRelativePath(src, node.SyntaxTree.FilePath).Replace('\\', '/')}:{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}";
}

internal sealed class Expressions(Dictionary<SyntaxTree, SemanticModel> models)
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<SyntaxNode, ISymbol?> symbols = new();

    public static ExpressionSyntax? BodyOf(MemberDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax { ExpressionBody.Expression: var body } => Bare(body),
        MethodDeclarationSyntax { Body.Statements: [ReturnStatementSyntax { Expression: { } body }] } => Bare(body),
        PropertyDeclarationSyntax { ExpressionBody.Expression: var body } => Bare(body),
        _ => null,
    };

    public static int Weight(SyntaxNode node) => node.DescendantNodesAndSelf().Count(n => n is InvocationExpressionSyntax or BinaryExpressionSyntax or IsPatternExpressionSyntax
        or ConditionalExpressionSyntax or ElementAccessExpressionSyntax or BaseObjectCreationExpressionSyntax or LiteralExpressionSyntax or MemberAccessExpressionSyntax { Parent: not InvocationExpressionSyntax });

    public string Key(SyntaxNode node) => node switch
    {
        InvocationExpressionSyntax call => "call " + SymbolOf(call.Expression)?.ToDisplayString(),
        MemberAccessExpressionSyntax read => "read " + SymbolOf(read.Name)?.ToDisplayString(),
        IdentifierNameSyntax => "read " + SymbolOf(node)?.ToDisplayString(),
        _ => node.Kind().ToString(),
    };

    public string WithoutNames(SyntaxNode node)
    {
        var numbers = new Dictionary<ISymbol, int>(SymbolEqualityComparer.Default);
        return Text(node);

        string Text(SyntaxNodeOrToken part) => part.AsNode() switch
        {
            null => part.ToString(),
            ParenthesizedExpressionSyntax inner => Text(inner.Expression),
            SimpleNameSyntax name when SymbolOf(name) is { } symbol => IsOfTheCode(symbol) ? Numbered(symbol) : symbol.ToDisplayString(),
            ParameterSyntax or SingleVariableDesignationSyntax when DeclaredBy(part.AsNode()!) is { } symbol => Numbered(symbol),
            var other => $"{other.RawKind}({string.Join(' ', other.ChildNodesAndTokens().Select(Text))})",
        };

        string Numbered(ISymbol symbol) => $"${(numbers.TryAdd(symbol, numbers.Count) ? numbers.Count - 1 : numbers[symbol])}";
    }

    public bool Fits(SyntaxNode body, SyntaxNode written) => new Match(this).Is(body, written);

    private static ExpressionSyntax? Bare(ExpressionSyntax? node) => node is ParenthesizedExpressionSyntax inner ? Bare(inner.Expression) : node;

    private static bool IsOfTheCode(ISymbol symbol) => symbol is ILocalSymbol or IParameterSymbol or IRangeVariableSymbol;

    private static bool Same(ISymbol? one, ISymbol? other) => one is not null && SymbolEqualityComparer.Default.Equals(one, other);

    private ISymbol? DeclaredBy(SyntaxNode node) => models[node.SyntaxTree].GetDeclaredSymbol(node);

    private ISymbol? SymbolOf(SyntaxNode node) => symbols.GetOrAdd(node, n =>
    {
        var info = models[n.SyntaxTree].GetSymbolInfo(n);
        var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
        return (symbol is IMethodSymbol { ReducedFrom: { } extension } ? extension : symbol)?.OriginalDefinition;
    });

    private bool Takes(ITypeSymbol wanted, SyntaxNode given) => models[given.SyntaxTree].GetTypeInfo(given).Type is { } type
        && (wanted.TypeKind == TypeKind.TypeParameter || type.AllInterfaces.Prepend(type).Any(t => Same(t.OriginalDefinition, wanted.OriginalDefinition)));

    private sealed class Match(Expressions code)
    {
        private readonly Dictionary<ISymbol, string> given = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ISymbol, ISymbol> paired = new(SymbolEqualityComparer.Default);

        public bool Is(SyntaxNode body, SyntaxNode written)
        {
            (body, written) = ((body as ExpressionSyntax) is { } b ? Bare(b)! : body, (written as ExpressionSyntax) is { } w ? Bare(w)! : written);
            if (body is IdentifierNameSyntax name) return IsNamed(code.SymbolOf(name), written);
            if (body is MemberAccessExpressionSyntax read && written is IdentifierNameSyntax or MemberAccessExpressionSyntax && code.SymbolOf(read.Expression) is INamedTypeSymbol) return Same(code.SymbolOf(read.Name), NameIn(written));
            if (body.RawKind != written.RawKind) return false;
            if (body is SimpleNameSyntax) return Same(code.SymbolOf(body), code.SymbolOf(written));
            if (body is TypeSyntax or LiteralExpressionSyntax) return body.ToString() == written.ToString();
            var (parts, others) = (body.ChildNodesAndTokens(), written.ChildNodesAndTokens());
            if (parts.Count != others.Count || !parts.Zip(others).All(pair => IsPart(pair.First, pair.Second))) return false;
            if (body is ParameterSyntax or SingleVariableDesignationSyntax && code.DeclaredBy(body) is { } one && code.DeclaredBy(written) is { } other) paired[one] = other;
            return true;
        }

        private ISymbol? NameIn(SyntaxNode node) => code.SymbolOf(node is MemberAccessExpressionSyntax read ? read.Name : node);

        private bool IsPart(SyntaxNodeOrToken part, SyntaxNodeOrToken other) =>
            part.IsNode && other.IsNode ? Is(part.AsNode()!, other.AsNode()!)
            : part.RawKind == other.RawKind && (!part.IsKind(SyntaxKind.InterpolatedStringTextToken) || part.ToString() == other.ToString());

        private bool IsNamed(ISymbol? symbol, SyntaxNode written)
        {
            if (symbol is ILocalSymbol or IRangeVariableSymbol or IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } })
                return code.SymbolOf(written) is { } local && Same(paired.TryAdd(symbol, local) ? local : paired[symbol], local);
            if (symbol is IParameterSymbol parameter) return written is ExpressionSyntax && code.Takes(parameter.Type, written) && Gives(symbol, written);
            if (symbol is IPropertySymbol { IsStatic: false } or IFieldSymbol { IsStatic: false } && written is MemberAccessExpressionSyntax read)
                return Same(symbol, code.SymbolOf(read.Name)) && Gives(symbol.ContainingType, read.Expression);
            return Same(symbol, NameIn(written));
        }

        private bool Gives(ISymbol to, SyntaxNode written) => written.NormalizeWhitespace().ToString() is var text && (given.TryAdd(to, text) || given[to] == text);
    }
}
