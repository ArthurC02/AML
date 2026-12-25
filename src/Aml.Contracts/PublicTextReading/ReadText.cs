using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Contracts.PublicTextReading;

public sealed record ReadTextItem(IReadOnlyList<string?>? Texts, IReadOnlyList<string?>? Names, IReadOnlyList<PartialDate?>? PublishedOn = null, bool? DigestOnly = null)
{
    public const int MaxTextLength = 5 * 1024 * 1024;
}

public sealed record ReadTextRequest(IReadOnlyList<ReadTextItem?>? Items, DateOnly? AsOf = null);

public sealed record ReadTextResponse(int SchemaVersion, IReadOnlyList<NewsStageReading?> Readings, IReadOnlyList<IReadOnlyList<NewsDigestReading>> Digests)
{
    public const int CurrentSchemaVersion = 2;
}
