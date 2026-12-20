using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Contracts.PublicTextReading;

/// <summary>No key, no Profile id: the answer is matched by position.</summary>
public sealed record ReadTextItem(IReadOnlyList<string?>? Texts, IReadOnlyList<string?>? Names, IReadOnlyList<PartialDate?>? PublishedOn = null, bool? DigestOnly = null)
{
    /// <summary>A Case's longest attached file (5 MB); a received page with a longer text is refused when fetched, and the bank's client refuses one from the platform (platform-contract.md).</summary>
    public const int MaxTextLength = 5 * 1024 * 1024;
}

/// <summary><c>AsOf</c> bounds a written year of an undated text.</summary>
public sealed record ReadTextRequest(IReadOnlyList<ReadTextItem?>? Items, DateOnly? AsOf = null);

public sealed record ReadTextResponse(int SchemaVersion, IReadOnlyList<NewsStageReading?> Readings, IReadOnlyList<IReadOnlyList<NewsDigestReading>> Digests)
{
    public const int CurrentSchemaVersion = 2;
}
