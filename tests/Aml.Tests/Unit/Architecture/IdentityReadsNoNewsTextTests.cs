using System.Text.RegularExpressions;

namespace Aml.Tests.Unit.Architecture;

/// <summary>
/// The identity rules compare each attached item's stated reading (PublicText.NewsStated) and never read its text: only
/// the adapter, Identity/PairTexts.cs, turns the items' texts into readings (identity-adjudication.md#real-dates,
/// platform-contract.md#the-document-reading). A source scan with comments and literals masked, deny by default: outside
/// the adapter no Identity file may call a text reader by name or touch a member <c>.Text</c> or a <c>Text:</c> property
/// pattern at all, except the lines listed in <see cref="Allowed"/>, each a use on another type. A rule that needs another
/// such use adds its line here with the reason.
/// </summary>
public class IdentityReadsNoNewsTextTests
{
    private const string Adapter = "src/Aml.Core/Identity/PairTexts.cs";

    private static readonly Regex TextRead = new(
        @"\bNewsIdentifiers\s*\.\s*Read\s*\(|\bStatedAges\s*\.\s*Find(?:All|Both)\s*\(|\bNewsStated\s*\.\s*Read\s*\(|\bRoleAChildCannotHold\s*\(");

    private static readonly Regex TextMember = new(@"\.\s*Text\b|\bText\s*:");

    // (file, a fragment of the line as written): the uses of .Text in Identity that are not an attached item's text.
    private static readonly (string File, string Line)[] Allowed =
    [
        // System.Text namespaces
        ("FellegiSunter.cs", "using System.Text.Json;"),
        ("FellegiSunter.cs", "using System.Text.Json.Serialization;"),
        ("NativeNames.cs", "using System.Text;"),
        ("NotesEvents.cs", "using System.Text.RegularExpressions;"),
        // an embedded table's content
        ("FellegiSunter.cs", "EmbeddedTables.Text(\"fs-synthetic-2-t1.json\")"),
        // a NewsIdentifier's value, out of the stated reading
        ("NewsStatedCheck.cs", "KeepBirthDate(i.Text, asOf, findings)"),
        ("NewsStatedCheck.cs", "!string.IsNullOrEmpty(i.Text)).Select(i => i.Text!)"),
        // the Profile's own notes (ProfileNotePart.Text) and their sentence spans: list data, read where it is
        ("NotesEvents.cs", "if (!MayHoldBirth(part.Text) && !MayHoldBirth(text)) continue;"),
        ("NotesEvents.cs", "var spans = SentenceSpans(part.Text, cjkEnds: true).ToList();"),
        ("NotesEvents.cs", ".SelectMany(part => Sentences(part.Text).Select("),
        ("NotesEvents.cs", "where first.Text is not null"),
        ("NotesEvents.cs", "select (starts[l], first.Text);"),
        ("NotesEvents.cs", "var at = flat.IndexOf(p.Text, from, StringComparison.Ordinal);"),
        ("NotesEvents.cs", "if (at < 0) return p.Text;"),
        ("NotesEvents.cs", "from = at + p.Text.Length;"),
        ("NotesEvents.cs", "return notes.Raw.Substring(at, p.Text.Length);"),
        ("NotesEvents.cs", "SentenceSpans(text, lineEnds).Select(s => s.Text);"),
    ];

    [Fact]
    public void Only_the_adapter_reads_news_text_in_Identity()
    {
        var repo = CoreDirectionTests.RepositoryRoot();
        var violations = new List<string>();
        var used = new HashSet<(string, string)>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(repo, "src", "Aml.Core", "Identity"), "*.cs", SearchOption.AllDirectories))
        {
            var path = Path.GetRelativePath(repo, file).Replace(Path.DirectorySeparatorChar, '/');
            if (path == Adapter) continue;
            var source = File.ReadAllText(file);
            var code = CoreDirectionTests.MaskNonCode(source);
            foreach (Match m in TextRead.Matches(code))
                violations.Add($"{path}: {m.Value}");
            var lines = source.Split('\n');
            foreach (Match m in TextMember.Matches(code))
            {
                var line = lines[code.AsSpan(0, m.Index).Count('\n')].Trim();
                var allowed = Allowed.FirstOrDefault(a => path.EndsWith("/" + a.File, StringComparison.Ordinal) && line.Contains(a.Line, StringComparison.Ordinal));
                if (allowed.File is null) violations.Add($"{path}: {line}");
                else used.Add(allowed);
            }
        }
        violations.AddRange(Allowed.Where(a => !used.Contains(a)).Select(a => $"allowed line no longer found: {a.File}: {a.Line}"));
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }
}
