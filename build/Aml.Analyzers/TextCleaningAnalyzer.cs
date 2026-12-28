using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TextCleaningAnalyzer() : RepositoryAnalyzer("AML0011", "Text cleaning outside its module")
{
    private const string RuleFileName = "text-cleaning.txt";

    private static readonly (string Rule, Regex Pattern)[] ForbiddenCode =
    [
        ("normalize", new(@"\.\s*Normalize\s*\(\s*(?:System\s*\.\s*Text\s*\.\s*)?NormalizationForm")),
        ("full-width", new(@"\b0x0*(?:FEE0|FF01|FF10|FF19|FF21|FF3A|FF41|FF5A|FF5E|3000|2028|2029)\b", RegexOptions.IgnoreCase)),
        ("ideograph range", new(@"\b0x0*(?:3400|4DBF|4E00|9FFF|F900|FAFF|20000|323AF|3FFFF|FFFD)\b", RegexOptions.IgnoreCase)),
        ("white-space removal", new(@"\.\s*Where\s*\(\s*(@?\w+)\s*=>\s*!\s*char\s*\.\s*IsWhiteSpace\s*\(\s*\1\s*\)\s*\)")),
        ("white-space split", new(@"\.\s*Split\s*\(\s*\(\s*char\s*\[\s*\]\s*\?\s*\)\s*null")),
    ];

    private static readonly HashSet<char> ForbiddenCharacters = new(new[]
    {
        0x25CB, 0x3007, 0x25EF, 0x25CF, 0xFF0A, 0xFF2F, 0x0085, 0x2028, 0x2029, 0x200B, 0x3000, 0x00A0,
        0x001C, 0x001D, 0x001E, 0x001F, 0xFFFD,
        0xFF10, 0xFF19, 0xFF21, 0xFF3A, 0xFF41, 0xFF5A, 0xFF01, 0xFF1F, 0x00B7, 0x2027, 0x30FB, 0xFF65, 0x3400, 0x9FFF,
    }.Select(c => (char)c));

    protected override IEnumerable<Finding> Findings(Repository repo)
    {
        if (!repo.IsProduct) return [];
        var rules = repo.Rules(RuleFileName);
        rules.OnlyKeys("module", "allow");
        var allows = rules.Keyed("allow").Select(a => (a.Row, Allowance: rules.Split(a, " "))).ToList();
        var allowed = new HashSet<(string File, string Rule)>(allows.Select(a => a.Allowance));
        var missing = rules.Keyed("module").Concat(allows.Select(a => (a.Row, a.Allowance.Before))).Where(r => repo.Missing(r.Item2))
            .Select(r => (rules.At(r.Item1), $"{RuleFileName}: {r.Item2}: no such file: update its row"));
        var unknown = allows.Where(a => !IsRule(a.Allowance.After)).Select(a => (rules.At(a.Row), $"{RuleFileName}: no rule of this name or character: {a.Row.Text}"));
        return repo.Sources().Where(f => !rules.Values("module").Contains(f.Path))
            .SelectMany(f => Violations(f.Path, repo.Text(f.Tree), allowed), (f, v) => (Place.Of(f.Tree, v.Index), v.Message)).Concat(missing).Concat(unknown);
    }

    private static bool IsRule(string name) => ForbiddenCode.Any(f => f.Rule == name) || (name.Length == 1 && ForbiddenCharacters.Contains(name[0]));

    public static IEnumerable<(int Index, string Message)> Violations(string path, string text, ISet<(string File, string Rule)> allowed)
    {
        var code = CSharpText.Mask(text);
        var characters = from m in CSharpText.NonCode.All(text)
                         where m.Value[0] == '\''
                         let c = Decode(m.Value.Substring(1, m.Value.Length - 2))
                         where c is not null && ForbiddenCharacters.Contains(c.Value) && !allowed.Contains((path, c.Value.ToString()))
                         select (m.Index, $"{path}: {m.Value} (U+{(int)c.Value:X4})");
        return ForbiddenCode.Where(f => !allowed.Contains((path, f.Rule)))
            .SelectMany(f => f.Pattern.All(code), (f, m) => (m.Index, $"{path}: {f.Rule}: {m.Value}")).Concat(characters);
    }

    private static char? Decode(string body)
    {
        if (body.Length == 1) return body[0];
        if (body.Length < 3 || body[0] != '\\') return null;
        var hex = body.Substring(2);
        var valid = body[1] switch { 'u' => hex.Length == 4, 'U' => hex.Length == 8, 'x' => hex.Length is >= 1 and <= 4, _ => false };
        return valid ? (char)int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : null;
    }
}
