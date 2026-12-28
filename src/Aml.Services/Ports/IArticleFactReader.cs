using Aml.Core.PublicTextReading.Digest;

namespace Aml.Services.Ports;

public interface IArticleFactReader
{
    string Version { get; }

    StageLimits Limits { get; }

    Task<IReadOnlyList<ArticleFactClaim>?> ReadAsync(string passages, TimeSpan timeout, CancellationToken ct);
}
