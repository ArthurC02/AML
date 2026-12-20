namespace Aml.Core.SharedKernel.Ids;

public sealed record IdempotencyKey(string Value)
{
    public string Value { get; } = Value ?? throw new ArgumentNullException(nameof(Value));

    public override string ToString() => Value;
}
