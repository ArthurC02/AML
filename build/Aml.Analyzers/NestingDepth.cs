using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Aml.Analyzers;

/// <summary>
/// The deepest nesting of control statements (if, for, foreach, while, do, switch statement, try, using with a resource, lock)
/// in each member body: else if is its if's level, catch and finally the try's, a case section's statements one below the
/// switch, a brace-less body like a block. A lambda body or local function adds no level: its statements continue from the
/// statement that holds it. Switch expressions, conditional operators and queries are expressions, not control statements.
/// Top-level statements are one member, "&lt;top-level statements&gt;". Read over tokens of the masked text, not the syntax
/// tree, so that it measures what the rule measured when its ratchet was set.
/// Not seen: preprocessor branches (all are read, as if active); a labelled statement (the label hides the statement after
/// it); a conditional operator inside a case label's when clause; a local function with attributes or a generic constraint
/// list; a user-defined operator's name (every operator is named "operator", the symbol not kept). A construct it misreads
/// can only lower or raise a member's count, never stop the scan.
/// </summary>
public static class NestingDepth
{
    public sealed class Member(string name, int line)
    {
        public string Name { get; } = name;
        public int Line { get; } = line;
        public int Depth { get; set; }
    }

    private static readonly Regex Directive = new(@"(?m)^[ \t]*#[^\r\n]*");
    private static readonly Regex Token = new(@"@?[\p{L}_]\w*|\d[\w.]*|=>|==|!=|<=|>=|&&|\|\||\?\?=?|\?\.|::|\+\+|--|->|[-+*/%&|^]=|\S");
    private static readonly Regex Identifier = new(@"^@?[\p{L}_]\w*$");

    public static List<Member> Measure(string source)
    {
        var code = Directive.Replace(CSharpText.Mask(source), m => new string(' ', m.Length));
        var tokens = new List<(string Text, int Line)>();
        var (line, at) = (1, 0);
        foreach (Match m in Token.Matches(code))
        {
            for (var i = at; i < m.Index; i++)
                if (code[i] == '\n') line++;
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
        private Member? topLevel;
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
                    TypeBody(end, kind, inType);
                    continue;
                }
                if (!inType) { TopLevelStatement(); continue; }
                Member(end, firstParen, name);
            }
        }

        private void TypeBody(int end, string kind, bool inType)
        {
            if (kind == "enum" && At(end) == "{") { p = Close(end) + 1; return; }
            p = end + 1;
            if (At(end) == ";") return;
            Members(inType: kind != "namespace" || inType);
            p++;
        }

        private void Member(int end, int firstParen, int name)
        {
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
                    if (t == "(" && firstParen < 0 && OpensParameters(i, angle)) firstParen = i;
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

        // A ( after a name, type arguments or an operator's symbol opens the parameters; one after a modifier, < or , is a tuple type.
        private bool OpensParameters(int i, int angle) =>
            At(i - 2) == "operator" || (angle == 0 && (At(i - 1) == ">" || (Identifier.IsMatch(At(i - 1)) && !MemberModifiers.Contains(At(i - 1)))));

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
            var member = new Member(name, line);
            Result.Add(member);
            parse();
            member.Depth = depth;
        }

        private void TopLevelStatement()
        {
            if (topLevel is null)
            {
                topLevel = new Member("<top-level statements>", tokens[p].Line);
                Result.Add(topLevel);
            }
            depth = topLevel.Depth;
            Step(0);
            topLevel.Depth = depth;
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
                    If(level);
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
                    Do(level);
                    return;
                case "switch":
                    Switch(level);
                    return;
                case "try":
                    Try(level);
                    return;
            }
            if (LocalFunction(level)) return;
            Expression(";", level);
        }

        private void If(int level)
        {
            p++;
            Group(level);
            Reach(level + 1);
            Statement(level + 1);
            if (Current != "else") return;
            p++;
            Statement(Current == "if" ? level : level + 1);
        }

        private void Do(int level)
        {
            p++;
            Reach(level + 1);
            Statement(level + 1);
            if (Current == "while") { p++; Group(level); }
            if (Current == ";") p++;
        }

        private void Switch(int level)
        {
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
        }

        private void Try(int level)
        {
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
            i = TypeSuffix(i);
            if (!Identifier.IsMatch(At(i))) return false;
            i++;
            if (At(i) == "<" && TypeArguments(i) is > 0 and var close) i = close;
            if (At(i) != "(") return false;
            i = Close(i) + 1;
            if (At(i) == "{") { p = i; Block(level); return true; }
            if (At(i) == "=>") { p = i + 1; Expression(";", level); return true; }
            return false;
        }

        // The index after a return type's qualified parts, type arguments, nullable marks and array ranks.
        private int TypeSuffix(int i)
        {
            while (true)
            {
                if (At(i) == "." && Identifier.IsMatch(At(i + 1))) i += 2;
                else if (At(i) == "<" && TypeArguments(i) is > 0 and var after) i = after;
                else if (At(i) == "?") i++;
                else if (At(i) == "[" && At(i + 1) is "]" or ",") i = Close(i) + 1;
                else return i;
            }
        }

        // The index after the > that closes the < at i, or -1 where it cannot be a type argument list.
        private int TypeArguments(int i)
        {
            var open = 0;
            for (; i < tokens.Count; i++)
            {
                var t = At(i);
                if (t == "<") open++;
                else if (t == ">" && --open == 0) return i + 1;
                else if (t is "(" or "[") i = Close(i);
                else if (t != ">" && !(Identifier.IsMatch(t) || t is "," or "." or "?")) return -1;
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
