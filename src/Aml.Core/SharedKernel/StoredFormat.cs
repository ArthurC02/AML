namespace Aml.Core.SharedKernel;

/// <summary>Here because the Case stamps it on every revision and the cross-cutting database checks it, which names no Case.</summary>
public static class StoredFormat
{
    // Raised when an existing column or the stored JSON format changes; an added optional field leaves it
    // (pipeline-api-and-batch.md#persistence).
    public const int Version = 14;
}
