using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization.NameForms;

public static partial class NameComparison
{
    public const string DiacriticVariant = "DIACRITIC_VARIANT";
    public const string NameOrderVariant = "NAME_ORDER_VARIANT";

    public const char UnknownCharacter = '?';

    public const double NameSimilarityThreshold = 0.90;

    private const int MaxStackallocChars = 512;

    private const int CombiningIotaSubscript = 0x0345;
    private const int LatinExtendedBEnd = 0x024F;
    private const int LatinExtendedAdditionalStart = 0x1E00;
    private const int LatinExtendedAdditionalEnd = 0x1EFF;
    private const int CjkRadicalsSupplementStart = 0x2E80;

    private static readonly Relaxation[] RelaxationsFewestFirst =
        [new(false, false, false), new(true, false, false), new(false, true, false), new(false, false, true),
         new(true, true, false), new(true, false, true), new(false, true, true), new(true, true, true)];

    private readonly record struct Relaxation(bool Order, bool Strip, bool Fold)
    {
        public string? Detail => Fold || Strip || Order ? EvidenceDetails.Joined(Codes()) : null;

        private IEnumerable<string> Codes()
        {
            if (Fold) yield return Findings.VariantCharacters;
            if (Strip) yield return DiacriticVariant;
            if (Order) yield return NameOrderVariant;
        }
    }

    [Flags]
    private enum Script { None = 0, Latin = 1, Cjk = 2, Other = 4 }

    public static bool IsName(string? value) =>
        SourceValues.NullIfPlaceholder(value) is { } written && TextFolding.Nfkc(written).Trim() is var name
        && name.Any(c => !char.IsWhiteSpace(c) && !char.IsDigit(c) && c is not ('-' or '/' or '.'))
        && !IdentificationNumberForm().IsMatch(name.Replace("-", "", StringComparison.Ordinal));

    [GeneratedRegex(@"^[A-Za-z]{1,2}[0-9]{6,}(?:[A-Za-z]|\([A-Za-z0-9]\))?$")]
    private static partial Regex IdentificationNumberForm();

    public static string NameKey(string name, bool foldVariants = false) => Key(name, new(Order: false, Strip: true, Fold: foldVariants), masks: false);

    private static string Key(string name, Relaxation relaxation, bool masks)
    {
        var written = masks ? NameMasks.Marked(TextFolding.Nfkc(name)) : TextFolding.Nfkc(name);
        var text = relaxation.Strip ? WithoutDiacritics(written) : written;
        using var pooled = text.Length * 2 > MaxStackallocChars ? new PooledArray<char>(text.Length * 2) : null;
        return Key(text, relaxation, pooled is null ? stackalloc char[text.Length * 2] : pooled.Span);
    }

    private static string Key(string text, Relaxation relaxation, Span<char> buffer)
    {
        var length = 0;
        foreach (var r in text.EnumerateRunes()) length += KeyRune(r, relaxation) is { Value: not 0 } k ? k.EncodeToUtf16(buffer[length..]) : 0;
        return new string(buffer[..length]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Rune KeyRune(Rune r, Relaxation relaxation)
    {
        if (TextCharacters.IsUnrenderable(r)) return new Rune(UnknownCharacter);
        if (!IsKeyCharacter(r, keepDiacritics: !relaxation.Strip)) return default;
        return relaxation.Fold && CharacterVariants.Canonical.TryGetValue(r.Value, out var v) ? new Rune(v) : Rune.ToUpperInvariant(r);
    }

    private static bool IsKeyCharacter(Rune r, bool keepDiacritics) =>
        Rune.IsLetterOrDigit(r) || Rune.GetUnicodeCategory(r) == UnicodeCategory.PrivateUse
        || (keepDiacritics && r.Value != CombiningIotaSubscript && Rune.GetUnicodeCategory(r) == UnicodeCategory.NonSpacingMark);

    private static string WithoutDiacritics(string s) => TextFolding.IsNormalizationInvariant(s) ? s
        : KanaWithVoicingMark().Replace(TextFolding.Nfd(s.Replace('đ', 'd').Replace('Đ', 'D')), m => TextFolding.Nfc(m.Value));

    [GeneratedRegex("[ぁ-ゖゝァ-ヺヽ][゙゚]")]
    private static partial Regex KanaWithVoicingMark();

    internal static string[] NameTokens(string name) => TextFolding.Nfkc(name).Split(TextCharacters.NameSeparators, StringSplitOptions.RemoveEmptyEntries);

    public static IEnumerable<string> NameKeys(string name, bool foldVariants = false) => Keys(name, new(Order: true, Strip: true, Fold: foldVariants), masks: false);

    public static IEnumerable<string> ExactKeys(string name) => ComparableKeys(name, new(Order: true, Strip: true, Fold: true));

    private static IEnumerable<string> ComparableKeys(string name, Relaxation relaxation) =>
        Keys(name, relaxation, masks: true).Where(k => k.Length > 0 && !k.Contains(UnknownCharacter, StringComparison.Ordinal));

    private static IEnumerable<string> Keys(string name, Relaxation relaxation, bool masks)
    {
        yield return Key(name, relaxation, masks);
        if (!relaxation.Order || NameTokens(name) is not [var first, .., var last] tokens) yield break;
        yield return Key(string.Join(' ', tokens[1..]) + " " + first, relaxation, masks);
        yield return Key(last + " " + string.Join(' ', tokens[..^1]), relaxation, masks);
    }

    internal static bool HasMask(string name) =>
        Key(name, new(Order: false, Strip: false, Fold: false), masks: true).Contains(UnknownCharacter, StringComparison.Ordinal);

    public static (ComparisonStatus Status, string? Detail) CompareNames(IEnumerable<string> subject, IEnumerable<string> profile)
    {
        var customers = subject.Where(IsName).ToList();
        var listed = profile.Where(IsName).ToList();
        if (customers.Count == 0) return (ComparisonStatus.SubjectMissing, null);
        if (listed.Count == 0) return (ComparisonStatus.ProfileMissing, null);
        if (IsExact(customers, listed, out var relaxations)) return (ComparisonStatus.Exact, relaxations);
        if (customers.Where(n => !HasMask(n)).Any(a => listed.Where(n => !HasMask(n)).Any(b => Romanization.SameReading(a, b))))
            return (ComparisonStatus.Partial, Findings.RomanizationVariant);
        return (ComparisonStatus.Partial,
            ComparablePairs(customers, listed) is { Count: > 0 } pairs ? SimilarityDetail(pairs) : EvidenceDetails.NotComparableCrossScript);
    }

    private static bool IsExact(List<string> subject, List<string> profile, out string? relaxationsUsed)
    {
        var used = Array.FindIndex(RelaxationsFewestFirst, relaxation => ShareAKey(subject, profile, relaxation));
        relaxationsUsed = used < 0 ? null : RelaxationsFewestFirst[used].Detail;
        return used >= 0;
    }

    private static bool ShareAKey(List<string> subject, List<string> profile, Relaxation relaxation) =>
        subject.SelectMany(n => ComparableKeys(n, relaxation)).Intersect(profile.SelectMany(n => ComparableKeys(n, relaxation))).Any();

    public static int? LowestEditDistance(IEnumerable<string> subject, IEnumerable<string> profile) =>
        ComparablePairs([.. subject.Where(IsName)], [.. profile.Where(IsName)]) is { Count: > 0 } pairs ? LowestEditDistance(pairs) : null;

    private static int LowestEditDistance(List<(string A, string B)> pairs) => pairs.Min(x => Similarity.Levenshtein(x.A, x.B));

    private static List<(string A, string B)> ComparablePairs(List<string> subject, List<string> profile) =>
        (from a in subject.SelectMany(n => NameKeys(n, true))
         from b in profile.SelectMany(n => NameKeys(n, true))
         where (Scripts(a) & Scripts(b)) != Script.None
         select (a, b)).ToList();

    private static string SimilarityDetail(List<(string A, string B)> pairs)
    {
        var jaroWinkler = pairs.Max(x => Similarity.JaroWinkler(x.A, x.B));
        return EvidenceDetails.NameNotIdentical(jaroWinkler, LowestEditDistance(pairs), similar: jaroWinkler >= NameSimilarityThreshold);
    }

    private static Script Scripts(string key)
    {
        var s = Script.None;
        foreach (var r in key.EnumerateRunes()) s |= ScriptOf(r);
        return s;
    }

    private static Script ScriptOf(Rune r)
    {
        if (Rune.GetUnicodeCategory(r) == UnicodeCategory.PrivateUse) return Script.Cjk;
        if (!Rune.IsLetter(r)) return Script.None;
        if (r.Value is <= LatinExtendedBEnd or (>= LatinExtendedAdditionalStart and <= LatinExtendedAdditionalEnd)) return Script.Latin;
        return r.Value >= CjkRadicalsSupplementStart ? Script.Cjk : Script.Other;
    }
}
