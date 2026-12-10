using System.Text;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.IdentityAdjudication;

/// <summary>
/// docs/domain/identity-rules.md#native-script-name-conflict: a signal on the NAME evidence, never a conclusion; silent
/// wherever the two native names are not comparable.
/// </summary>
public static class NativeNames
{
    public static (string Customer, string Profile)? Find(IReadOnlyList<string> subject, IReadOnlyList<string> profile, ComparisonStatus nameStatus, string? nameDetail)
    {
        if (nameStatus != ComparisonStatus.Exact && nameDetail != Findings.RomanizationVariant) return null;
        var s = subject.Where(HasHan).ToList();
        var p = profile.Where(HasHan).ToList();
        if (s.Count == 0 || p.Count == 0 || !s.All(NativeNameForms.IsCompleteNativeName) || !p.All(NativeNameForms.IsCompleteNativeName)) return null;
        if (s.Any(a => p.Any(b => MayBeSame(a, b) || OneApart(a, b)))) return null;
        return s.SelectMany(a => p.Where(b => Length(a) == Length(b)), (a, b) => ((string, string)?)(a, b)).FirstOrDefault();
    }

    /// <summary>Wider than name equality (IdentityAdjudication/Data/possibly-same-characters.txt joins variants transitively), and used only to silence.</summary>
    public static bool MayBeSameCharacter(Rune a, Rune b) => Class(a) == Class(b);

    private static bool MayBeSame(string a, string b) =>
        NameComparison.NameKeys(a).Any(x => NameComparison.NameKeys(b).Any(y => x.EnumerateRunes().Select(Class).SequenceEqual(y.EnumerateRunes().Select(Class))));

    private static readonly Dictionary<int, int> Parent = BuildClasses();

    private static int Fold(Rune r) => Rune.GetRuneAt(NameComparison.NameKey(r.ToString(), foldVariants: true), 0).Value;

    private static int Class(Rune r)
    {
        var c = Fold(r);
        while (Parent.TryGetValue(c, out var p) && p != c) c = p;
        return c;
    }

    private static Dictionary<int, int> BuildClasses()
    {
        var parent = new Dictionary<int, int>();
        int Root(int c)
        {
            while (parent.TryGetValue(c, out var p) && p != c) c = p;
            return c;
        }
        foreach (var line in EmbeddedTables.Lines("possibly-same-characters.txt"))
        {
            var pair = line.EnumerateRunes().Select(Fold).ToArray();
            var (x, y) = (Root(pair[0]), Root(pair[1]));
            if (x != y) parent[x] = y;
        }
        return parent;
    }

    public static bool In(Evidence? name) => name?.Detail?.Split('；').Contains(ReasonCodes.NativeNameConflict) == true;

    private static bool HasHan(string name) => NameComparison.NameKey(name).EnumerateRunes().Any(IsHan);

    private static bool IsHan(Rune r) => CjkText.IsHanIdeograph(r);

    private static int Length(string name) => NameComparison.NameKey(name).EnumerateRunes().Count();

    // An omitted or added character (張偉 against 張文偉) is a data-entry difference, not another name: silent.
    private static bool OneApart(string a, string b) =>
        NameComparison.NameKeys(a, true).Any(x => NameComparison.NameKeys(b, true).Any(y => DropsOne(x, y) || DropsOne(y, x)));

    private static bool DropsOne(string longer, string shorter)
    {
        var l = longer.EnumerateRunes().Select(Class).ToArray();
        var s = shorter.EnumerateRunes().Select(Class).ToArray();
        if (l.Length != s.Length + 1) return false;
        return Enumerable.Range(0, l.Length).Any(skip => l.Where((_, i) => i != skip).SequenceEqual(s));
    }
}
