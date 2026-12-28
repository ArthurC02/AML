using Aml.Core.PublicTextReading.Digest;
using Aml.Services.Ports;

namespace Aml.Tests;

public sealed class FakeArticleFactReader(Func<string, TimeSpan, IReadOnlyList<ArticleFactClaim>?> answer) : IArticleFactReader
{
    public string Version => "test:prompt";

    public StageLimits Limits => FakeStageReader.LlmLimits;

    public List<(string Passages, TimeSpan Timeout)> Calls { get; } = [];

    public Task<IReadOnlyList<ArticleFactClaim>?> ReadAsync(string passages, TimeSpan timeout, CancellationToken ct)
    {
        Calls.Add((passages, timeout));
        return Task.FromResult(answer(passages, timeout));
    }
}
