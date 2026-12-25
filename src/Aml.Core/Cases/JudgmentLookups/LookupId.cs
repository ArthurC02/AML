namespace Aml.Core.Cases.JudgmentLookups;

public sealed record LookupId(string Value)
{
    public string Value { get; } = Value ?? throw new ArgumentNullException(nameof(Value));

    /// <summary>Route binding: any text is one.</summary>
    public static bool TryParse(string? text, out LookupId? id) => (id = text is null ? null : new(text)) is not null;

    public override string ToString() => Value;
}
