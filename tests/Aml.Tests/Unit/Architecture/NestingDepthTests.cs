using System.Text.RegularExpressions;

namespace Aml.Tests.Unit.Architecture;

/// <summary>
/// Nested if/for is a modelling failure (the user's rule): new code nests no control statement deeper than 2. Each method body
/// under src/ is measured on its source with comments and literals masked; the files that nest deeper today are a ratchet
/// table of counts that may only be lowered, row by row, as the code is remodelled.
/// </summary>
public class NestingDepthTests
{
    // One row a file that today has a method deeper than 2: its count of methods at depth 3 and at depth 4 or more.
    private static readonly Dictionary<string, (int Three, int FourOrMore)> Ratchet = new()
    {
        ["src/Aml.Core/Normalization/NameComparison.cs"] = (1, 0),
        ["src/Aml.Core/Normalization/Similarity.cs"] = (1, 0),
        ["src/Aml.Core/Normalization/SourceValues.cs"] = (2, 0),
        ["src/Aml.Core/Pages/PageReading.cs"] = (2, 0),
        ["src/Aml.Core/PublicText/NewsDigest.Events.cs"] = (2, 1),
        ["src/Aml.Core/PublicText/NewsDigest.People.cs"] = (1, 1),
        ["src/Aml.Core/PublicText/NewsIdentifiers.cs"] = (2, 0),
        ["src/Aml.Core/PublicText/NewsModelReading.CourtOrder.cs"] = (1, 1),
        ["src/Aml.Core/PublicText/NewsModelReading.cs"] = (0, 2),
        ["src/Aml.Core/PublicText/NewsStated.cs"] = (1, 0),
        ["src/Aml.Core/Retrieval/AliasProfiles.cs"] = (1, 0),
        ["src/Aml.Core/Retrieval/Bm25Scorer.cs"] = (1, 0),
        ["src/Aml.Core/Retrieval/NameTerms.cs"] = (1, 0),
        ["src/Aml.Core/Retrieval/ProfileIndex.cs"] = (2, 1),
        ["src/Aml.Core/Retrieval/ProfileMerge.cs"] = (3, 0),
        ["src/Aml.Core/Retrieval/TermPostings.cs"] = (1, 0),
        ["src/Aml.Core/Screening/Stage/LegalStageReading.cs"] = (1, 0),
        ["src/Aml.Core/Screening/Stage/RulingForm.cs"] = (1, 0),
        ["src/Aml.Core/Screening/Stage/SecondLook.cs"] = (2, 0),
        ["src/Aml.Core/Screening/Stage/StageText.cs"] = (2, 0),
        ["src/Aml.Core/Shared/TextSpacing.cs"] = (1, 0),
        ["src/Aml.Core/Subjects/Subjects.cs"] = (3, 0),
        // HtmlExport.CheckDepth: a tree walk that keeps elements only; the filter could only move into an enumeration that
        // allocates per node.
        ["src/Aml.Infra/Html/HtmlExport.cs"] = (1, 0),
        // BertWordPiece.Words: the tokenizer's character loop is an iterator; a word's end yields from inside it, which no
        // method of its own can do.
        ["src/Aml.Infra/Models/BertWordPiece.cs"] = (1, 0),
    };

    [Fact]
    public void No_file_nests_control_statements_deeper_than_its_row_allows()
    {
        var repo = CoreDirectionTests.RepositoryRoot();
        var problems = new List<string>();
        var seen = new HashSet<string>();
        var files = Directory.EnumerateFiles(Path.Combine(repo, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(repo, p).Replace('\\', '/'))
            .Where(p => !p.Contains("/bin/", StringComparison.Ordinal) && !p.Contains("/obj/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var deep = NestingDepth.Measure(File.ReadAllText(Path.Combine(repo, file))).Where(m => m.Depth > 2).ToList();
            var counts = (Three: deep.Count(m => m.Depth == 3), FourOrMore: deep.Count(m => m.Depth >= 4));
            var allowed = Ratchet.GetValueOrDefault(file);
            if (Ratchet.ContainsKey(file)) seen.Add(file);
            if (counts == allowed) continue;
            var methods = string.Join("; ", deep.Select(m => $"{m.Name} (line {m.Line}) depth {m.Depth}"));
            problems.Add(counts.Three > allowed.Three || counts.FourOrMore > allowed.FourOrMore
                ? $"{file}: {counts.Three} methods at depth 3 and {counts.FourOrMore} at 4+, the table allows {allowed.Three} and {allowed.FourOrMore}; all of the file's methods deeper than 2, the new one among them: {methods}"
                : $"{file}: {counts.Three} methods at depth 3 and {counts.FourOrMore} at 4+, fewer than the table's {allowed.Three} and {allowed.FourOrMore}: lower its row");
        }
        problems.AddRange(Ratchet.Keys.Where(f => !seen.Contains(f)).Select(f => $"{f}: no such file: remove its row"));
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [InlineData("var x = 1; x++; return;", 0)]
    [InlineData("for (var i = 0; i < 3; i++) { if (i > 1) { } }", 2)]
    [InlineData("if (a) { for (;;) { if (b) break; } }", 3)]
    [InlineData("if (a) { } else if (b) { } else if (c) { } else { }", 1)]
    [InlineData("if (a) { } else if (b) { if (c) { } } else { while (d) { } }", 2)]
    [InlineData("foreach (var x in xs) if (x) y();", 2)]
    [InlineData("foreach (var x in xs) foreach (var y in x) if (y) z(); else w();", 3)]
    [InlineData("foreach (var x in xs) { xs.ForEach(y => { foreach (var z in y) { } }); }", 2)]
    [InlineData("var f = (int y) => { if (y > 0) { } }; F(delegate { while (b) { } });", 1)]
    [InlineData("if (a) { int F(int x) { if (x > 0) { return 1; } return 0; } }", 2)]
    [InlineData("switch (x) { case 1: if (y) { } break; case { A: 2 }: default: break; }", 2)]
    [InlineData("try { } catch (E e) when (f) { if (a) { } } finally { }", 2)]
    [InlineData("do { if (a) { } } while (b);", 2)]
    [InlineData("using (var s = Open()) { lock (o) { } }", 2)]
    [InlineData("using var s = Open(); if (a) { }", 1)]
    [InlineData("var y = x switch { 1 => a ? b : c, _ => new Y { Z = 0 } }; var q = from v in vs where v select v;", 0)]
    [InlineData("if (a) { var s = \"if (b) { for (;;) { } }\"; }", 1)]
    [InlineData("if (a) { /* if (b) { while (c) { } } */ // for (;;) { if (d) { } }\n }", 1)]
    public void The_measure_counts_control_statement_nesting(string body, int expected) =>
        Assert.Equal(expected, Assert.Single(NestingDepth.Measure($"class C {{ void M() {{ {body} }} }}")).Depth);

    [Fact]
    public void The_measure_names_each_member_with_a_body()
    {
        const string source = """
            namespace N;
            public sealed class C(int a)
            {
                private static readonly Func<int, int> Field = x => { if (x > 0) { if (x > 1) { } } return x; };
                public int Property { get { foreach (var y in Ys) { } return 0; } set => Set(value); }
                public int Arrow => a;
                public C() : this(0) { }
                private static void F<T>() where T : class { while (true) { } }
                private static (bool A, int B) Pair(int x) { if (x > 0) { } return (true, x); }
                private Task<(string? U, int V)> G() => Run(() => { lock (this) { } });
                public static bool operator ==(C x, C y) { if (x.a > 0) { } return true; }
                public static bool operator <(C x, C y) { while (x.a < y.a) { } return true; }
            }
            """;
        Assert.Equal(
            new[]
            {
                ("Field", 4, 2), ("Property.get", 5, 1), ("Property.set", 5, 0), ("Arrow", 6, 0), ("C", 7, 0), ("F", 8, 1), ("Pair", 9, 1), ("G", 10, 1),
                ("operator", 11, 1), ("operator", 12, 1),
            },
            NestingDepth.Measure(source).Select(m => (m.Name, m.Line, m.Depth)));
    }
}

/// <summary>
/// The deepest nesting of control statements (if, for, foreach, while, do, switch statement, try, using with a resource, lock)
/// in each member body: else if is its if's level, catch and finally the try's, a case section's statements one below the
/// switch, a brace-less body like a block. A lambda body or local function adds no level: its statements continue from the
/// statement that holds it. Switch expressions, conditional operators and queries are expressions, not control statements.
/// Top-level statements are one member, "&lt;top-level statements&gt;".
/// Not seen: preprocessor branches (all are read, as if active); a labelled statement (the label hides the statement after
/// it); a conditional operator inside a case label's when clause; a local function with attributes or a generic constraint
/// list; a user-defined operator's name (every operator is named "operator", the symbol not kept). A construct it misreads can only lower or raise a member's count, never stop the scan.
/// </summary>
internal static class NestingDepth
{
    internal sealed record Member(string Name, int Line, int Depth);

    private static readonly Regex Directive = new(@"(?m)^[ \t]*#[^\r\n]*");
    private static readonly Regex Token = new(@"@?[\p{L}_]\w*|\d[\w.]*|=>|==|!=|<=|>=|&&|\|\||\?\?=?|\?\.|::|\+\+|--|->|[-+*/%&|^]=|\S");
    private static readonly Regex Identifier = new(@"^@?[\p{L}_]\w*$");

    internal static List<Member> Measure(string source)
    {
        var code = Directive.Replace(CoreDirectionTests.MaskNonCode(source), m => new string(' ', m.Length));
        var tokens = new List<(string Text, int Line)>();
        var (line, at) = (1, 0);
        foreach (Match m in Token.Matches(code))
        {
            line += code.AsSpan(at, m.Index - at).Count('\n');
            at = m.Index;
            tokens.Add((m.Value, line));
        }
        var parser = new Parser(tokens);
        parser.Members(inType: false);
        return parser.Result;
    }

    private sealed class Parser(List<(string Text, int Line)> tokens)
    {
        private static readonly HashSet<string> TypeKeywords = ["class", "struct", "interface", "record", "enum", "namespace"];
        private static readonly HashSet<string> Modifiers = ["static", "async", "unsafe", "extern"];
        private static readonly HashSet<string> MemberModifiers =
            ["public", "private", "protected", "internal", "file", "static", "async", "unsafe", "extern", "readonly", "override", "virtual",
             "abstract", "sealed", "new", "partial", "required", "ref", "implicit", "explicit"];
        // Words that start a statement or an expression, never a local function's return type.
        private static readonly HashSet<string> NotATypeName =
            ["return", "throw", "yield", "await", "new", "goto", "break", "continue", "else", "case", "default", "typeof", "nameof", "sizeof", "is", "as", "var"];

        private int p;
        private int depth;
        private int? topLevel;
        public List<Member> Result { get; } = [];

        private string At(int i) => i < tokens.Count ? tokens[i].Text : "";
        private string Current => At(p);
        private bool AtEnd => p >= tokens.Count;

        public void Members(bool inType)
        {
            while (!AtEnd && Current != "}")
            {
                if (Current == ";") { p++; continue; }
                if (Current == "[") { p = Close(p) + 1; continue; }
                if (!inType && Current is "using" or "global" or "extern" && At(p + 1) != "(")
                {
                    while (!AtEnd && Current != ";") p++;
                    continue;
                }
                var (end, firstParen, kind, name) = Head();
                if (kind is not null && At(end) is "{" or ";")
                {
                    if (kind == "enum" && At(end) == "{") { p = Close(end) + 1; continue; }
                    p = end + 1;
                    if (At(end) == ";") continue;
                    Members(inType: kind != "namespace" || inType);
                    p++;
                    continue;
                }
                if (!inType) { TopLevelStatement(); continue; }
                var nameLine = name < 0 ? tokens[Math.Min(p, tokens.Count - 1)].Line : tokens[name].Line;
                var memberName = name < 0 ? "?" : At(name);
                switch (At(end))
                {
                    case "=" or "=>":
                        p = end + 1;
                        Body(memberName, nameLine, () => Expression(";"));
                        break;
                    case "{" when firstParen >= 0:
                        p = end;
                        Body(memberName, nameLine, Block);
                        break;
                    case "{":
                        p = end + 1;
                        Accessors(memberName);
                        if (Current == "=") { p++; Body(memberName, nameLine, () => Expression(";")); }
                        break;
                    case "}":
                        p = end;
                        break;
                    default:
                        p = end + 1;
                        break;
                }
            }
        }

        // From p to the token that ends a member's head (; { = => or an unmatched }): the first ( at its level, the first type
        // keyword before it, and the member's name, the last identifier outside type arguments before the ( or the end.
        private (int End, int FirstParen, string? Kind, int Name) Head()
        {
            var (i, firstParen, name, angle) = (p, -1, -1, 0);
            string? kind = null;
            for (; i < tokens.Count; i++)
            {
                var t = At(i);
                if (t is ";" or "{" or "}" or "=" or "=>") break;
                if (t is "(" or "[")
                {
                    // A ( after a name, type arguments or an operator's symbol opens the parameters; one after a modifier, < or ,
                    // is a tuple type.
                    if (t == "(" && firstParen < 0 && (At(i - 2) == "operator"
                        || (angle == 0 && (At(i - 1) == ">" || (Identifier.IsMatch(At(i - 1)) && !MemberModifiers.Contains(At(i - 1)))))))
                        firstParen = i;
                    i = Close(i);
                    continue;
                }
                if (firstParen >= 0) continue;
                if (kind is null && TypeKeywords.Contains(t)) kind = t;
                if (t == "<") angle++;
                else if (t == ">" && angle > 0) angle--;
                else if (angle == 0 && Identifier.IsMatch(t)) name = i;
            }
            return (i, firstParen, kind, name);
        }

        private void Accessors(string property)
        {
            while (!AtEnd && Current != "}")
            {
                var accessor = Current;
                var line = tokens[p].Line;
                while (!AtEnd && Current is not ("{" or "=>" or ";" or "}")) { accessor = Current; p++; }
                if (Current == "{") Body($"{property}.{accessor}", line, Block);
                else if (Current == "=>") { p++; Body($"{property}.{accessor}", line, () => Expression(";")); }
                else if (Current == ";") p++;
            }
            p++;
        }

        private void Body(string name, int line, Action parse)
        {
            depth = 0;
            Result.Add(new(name, line, 0));
            var index = Result.Count - 1;
            parse();
            Result[index] = Result[index] with { Depth = depth };
        }

        private void TopLevelStatement()
        {
            if (topLevel is not { } index)
            {
                Result.Add(new("<top-level statements>", tokens[p].Line, 0));
                topLevel = index = Result.Count - 1;
            }
            depth = Result[index].Depth;
            Step(0);
            Result[index] = Result[index] with { Depth = depth };
        }

        private void Reach(int level) => depth = Math.Max(depth, level);

        private void Block() => Block(0);

        private void Block(int level)
        {
            p++;
            while (!AtEnd && Current != "}") Step(level);
            p++;
        }

        // A statement that always moves on, even over a token it cannot read (a stray closing bracket).
        private void Step(int level)
        {
            var before = p;
            Statement(level);
            if (p == before) p++;
        }

        private void Statement(int level)
        {
            switch (Current)
            {
                case "{":
                    Block(level);
                    return;
                case ";":
                    p++;
                    return;
                case "[":
                    p = Close(p) + 1;
                    Statement(level);
                    return;
                case "if":
                    p++;
                    Group(level);
                    Reach(level + 1);
                    Statement(level + 1);
                    if (Current != "else") return;
                    p++;
                    Statement(Current == "if" ? level : level + 1);
                    return;
                case "for" or "foreach" or "while" or "lock":
                    p++;
                    Group(level);
                    Reach(level + 1);
                    Statement(level + 1);
                    return;
                case "using" when At(p + 1) == "(":
                    p++;
                    Group(level);
                    Reach(level + 1);
                    // Stacked usings share one level.
                    Statement(Current == "using" && At(p + 1) == "(" ? level : level + 1);
                    return;
                case "await" when At(p + 1) is "foreach" || (At(p + 1) == "using" && At(p + 2) == "("):
                    p++;
                    Statement(level);
                    return;
                case "fixed":
                    p++;
                    Group(level);
                    Statement(level);
                    return;
                case "checked" or "unchecked" or "unsafe" when At(p + 1) == "{":
                    p++;
                    Block(level);
                    return;
                case "do":
                    p++;
                    Reach(level + 1);
                    Statement(level + 1);
                    if (Current == "while") { p++; Group(level); }
                    if (Current == ";") p++;
                    return;
                case "switch":
                    p++;
                    Group(level);
                    Reach(level + 1);
                    if (Current != "{") return;
                    p++;
                    while (!AtEnd && Current != "}")
                    {
                        if (Current == "case") CaseLabel(level);
                        else if (Current == "default" && At(p + 1) == ":") p += 2;
                        else Step(level + 1);
                    }
                    p++;
                    return;
                case "try":
                    p++;
                    Reach(level + 1);
                    Block(level + 1);
                    while (Current == "catch")
                    {
                        p++;
                        if (Current == "(") Group(level);
                        if (Current == "when") { p++; Group(level); }
                        Block(level + 1);
                    }
                    if (Current == "finally") { p++; Block(level + 1); }
                    return;
            }
            if (LocalFunction(level)) return;
            Expression(";", level);
        }

        private void CaseLabel(int level)
        {
            p++;
            while (!AtEnd && Current != ":")
            {
                if (Current is "(" or "[" or "{") Group(level);
                else p++;
            }
            p++;
        }

        // A local function: modifiers, a return type, a name, a parameter list, then a block or an arrow.
        private bool LocalFunction(int level)
        {
            var i = p;
            while (Modifiers.Contains(At(i))) i++;
            if (At(i) == "(") i = Close(i) + 1;
            else if (Identifier.IsMatch(At(i)) && !NotATypeName.Contains(At(i))) i++;
            else return false;
            while (true)
            {
                if (At(i) == "." && Identifier.IsMatch(At(i + 1))) i += 2;
                else if (At(i) == "<" && TypeArguments(i) is > 0 and var after) i = after;
                else if (At(i) == "?") i++;
                else if (At(i) == "[" && At(i + 1) is "]" or ",") i = Close(i) + 1;
                else break;
            }
            if (!Identifier.IsMatch(At(i))) return false;
            i++;
            if (At(i) == "<" && TypeArguments(i) is > 0 and var close) i = close;
            if (At(i) != "(") return false;
            i = Close(i) + 1;
            if (At(i) == "{") { p = i; Block(level); return true; }
            if (At(i) == "=>") { p = i + 1; Expression(";", level); return true; }
            return false;
        }

        // The index after the > that closes the < at i, or -1 where it cannot be a type argument list.
        private int TypeArguments(int i)
        {
            var open = 0;
            for (; i < tokens.Count; i++)
            {
                var t = At(i);
                if (t == "<") open++;
                else if (t == ">") { if (--open == 0) return i + 1; }
                else if (t is "(" or "[") i = Close(i);
                else if (!(Identifier.IsMatch(t) || t is "," or "." or "?")) return -1;
            }
            return -1;
        }

        private void Group(int level)
        {
            var close = At(p) switch { "(" => ")", "[" => "]", _ => "}" };
            p++;
            Expression(close, level);
        }

        private void Expression(string close) => Expression(close, 0);

        // Tokens up to close at this level; a block after => or delegate is a body, read as statements at the same level.
        private void Expression(string close, int level)
        {
            while (!AtEnd)
            {
                var t = Current;
                if (t == close) { p++; return; }
                if (t is ")" or "]" or "}") return;
                if (t == "delegate")
                {
                    p++;
                    if (Current == "(") Group(level);
                    if (Current == "{") Block(level);
                    continue;
                }
                if (t == "{" && At(p - 1) == "=>") { Block(level); continue; }
                if (t is "(" or "[" or "{") { Group(level); continue; }
                p++;
            }
        }

        // The index of the bracket that closes the one at i, or the last token.
        private int Close(int i)
        {
            var open = 0;
            for (; i < tokens.Count; i++)
            {
                if (At(i) is "(" or "[" or "{") open++;
                else if (At(i) is ")" or "]" or "}" && --open == 0) return i;
            }
            return tokens.Count - 1;
        }
    }
}
