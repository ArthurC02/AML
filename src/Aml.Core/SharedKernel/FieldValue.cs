namespace Aml.Core.SharedKernel;

public sealed record FieldValue(string? Value, ValueState State, string? Detail = null);
