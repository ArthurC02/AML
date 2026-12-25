namespace Aml.Core.SharedKernel.Ids;

public sealed record JudgmentId
{
    public const int MaxLength = 200;

    private const int Parts = 6;
    private const int CourtLength = 3;

    private JudgmentId(string value) => Value = value;

    public string Value { get; }

    public string Court => Value[..CourtLength];

    public string Kind => Value[CourtLength].ToString();

    public static bool TryParse(string? text, out JudgmentId? id)
    {
        var value = text?.Trim() ?? "";
        var parts = value.Split(',');
        var shaped = value.Length <= MaxLength && parts.Length == Parts && parts[0].Length == CourtLength + 1 && parts[0].All(char.IsAsciiLetterUpper)
            && parts.All(p => p.Length > 0) && !value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c));
        id = shaped ? new(value) : null;
        return shaped;
    }

    public static JudgmentId Parse(string text) => TryParse(text, out var id) ? id! : throw new FormatException("Not a judgment id.");

    public override string ToString() => Value;
}
