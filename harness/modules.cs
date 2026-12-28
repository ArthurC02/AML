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

var uses = sources.Where(tree => !tree.FilePath.Contains($"{separator}obj{separator}")).AsParallel().SelectMany(UsesIn).Distinct().ToList();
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
