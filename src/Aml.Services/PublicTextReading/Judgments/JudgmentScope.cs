using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.PublicTextReading.Judgments;

public sealed record JudgmentScope(IReadOnlyList<string> Kinds, IReadOnlyList<string> Courts)
{
    public static readonly JudgmentScope Default = new(["M"], []);

    /// <summary>Null when a value is no kind letter or no court's three letters: a scope that would silently collect nothing.</summary>
    public static JudgmentScope? Of(IReadOnlyList<string> kinds, IReadOnlyList<string> courts) =>
        kinds.All(k => Letters(k, 1)) && courts.All(c => Letters(c, 3)) ? new(kinds.Count == 0 ? Default.Kinds : kinds, courts) : null;

    private static bool Letters(string text, int length) => text.Length == length && text.All(char.IsAsciiLetterUpper);

    public bool Covers(JudgmentId id) => Kinds.Contains(id.Kind) && (Courts.Count == 0 || Courts.Contains(id.Court));

    public override string ToString() => $"{Listed(Kinds)} of {(Courts.Count == 0 ? "every court" : Listed(Courts))}";

    private static string Listed(IEnumerable<string> values) => string.Join(',', values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
}
