namespace Aml.Core.SharedKernel.Ids;

/// <summary>A court judgment's id as the court gives it (external-sources.md#court-judgments-source-1): court and kind, year, case
/// word, number, date, serial number, between commas. The same id read again is the same judgment, whose text may have changed.</summary>
public sealed record JudgmentId
{
    /// <summary>Far above any id the source shows; a longer text is no id.</summary>
    public const int MaxLength = 200;

    private const int Parts = 6;
    private const int CourtLength = 3;

    private JudgmentId(string value) => Value = value;

    public string Value { get; }

    /// <summary>The court's three letters.</summary>
    public string Court => Value[..CourtLength];

    /// <summary>The letter after the court: V civil, M criminal, A administrative, P disciplinary, C constitutional.</summary>
    public string Kind => Value[CourtLength].ToString();

    /// <summary>White space around the text is no part of the id: the source's own example has some.</summary>
    public static bool TryParse(string? text, out JudgmentId? id)
    {
        var value = text?.Trim() ?? "";
        var parts = value.Split(',');
        var shaped = value.Length <= MaxLength && parts.Length == Parts && parts[0].Length == CourtLength + 1 && parts[0].All(char.IsAsciiLetterUpper)
            && parts.All(p => p.Length > 0) && !value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c));
        id = shaped ? new(value) : null;
        return shaped;
    }

    /// <summary>For text that must already be an id: anything else is a defect.</summary>
    public static JudgmentId Parse(string text) => TryParse(text, out var id) ? id! : throw new FormatException("Not a judgment id.");

    public override string ToString() => Value;
}
