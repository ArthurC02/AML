namespace Aml.Core.Cases;

public sealed record TriggerEventId(string Value)
{
    public string Value { get; } = Value ?? throw new ArgumentNullException(nameof(Value));

    public override string ToString() => Value;
}
