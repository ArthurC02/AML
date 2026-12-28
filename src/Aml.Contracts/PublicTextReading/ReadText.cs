using System.ComponentModel.DataAnnotations;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Contracts.PublicTextReading;

public sealed record AskedText(string? Text = null, string? DocumentId = null, string? TextHash = null);

public sealed record ReadTextItem([property: Required, MinLength(1)] IReadOnlyList<AskedText?>? Texts, [property: Required] IReadOnlyList<string?>? Names, IReadOnlyList<PartialDate?>? PublishedOn = null, bool? DigestOnly = null)
{
    public const int MaxTextLength = 5 * 1024 * 1024;
}

public sealed record ReadTextRequest([property: Required, MinLength(1), MaxLength(ReadTextRequest.MaxItems)] IReadOnlyList<ReadTextItem?>? Items, DateOnly? AsOf = null)
{
    public const int MaxItems = 100;

    public const int MaxBytes = 10 * 1024 * 1024;
}

public sealed record ReadTextLine(string Item, NewsStageReading? Reading = null, IReadOnlyList<NewsDigestReading>? Digests = null, ReadTextProblem? Problem = null);
