namespace Aml.Core.Search;

public sealed record SearchId(string Value)
{
    public string Value { get; } = Value ?? throw new ArgumentNullException(nameof(Value));

    public static bool TryParse(string? text, out SearchId? id) => (id = text is null ? null : new(text)) is not null;

    public override string ToString() => Value;
}
