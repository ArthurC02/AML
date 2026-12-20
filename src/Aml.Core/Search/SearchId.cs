namespace Aml.Core.Search;

public sealed record SearchId(string Value)
{
    public string Value { get; } = Value ?? throw new ArgumentNullException(nameof(Value));

    public override string ToString() => Value;
}
