namespace Aml.Core.SharedKernel.Ids;

public sealed record CaseId(string Value)
{
    public string Value { get; } = Value ?? throw new ArgumentNullException(nameof(Value));

    public static bool TryParse(string? text, out CaseId? id) => (id = text is null ? null : new(text)) is not null;

    public override string ToString() => Value;
}
