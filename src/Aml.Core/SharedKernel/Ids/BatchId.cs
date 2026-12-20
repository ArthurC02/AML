namespace Aml.Core.SharedKernel.Ids;

public sealed record BatchId(string Value)
{
    public string Value { get; } = Value ?? throw new ArgumentNullException(nameof(Value));

    /// <summary>Route binding: any text is one.</summary>
    public static bool TryParse(string? text, out BatchId? id) => (id = text is null ? null : new(text)) is not null;

    public override string ToString() => Value;
}
