using System.Collections.Concurrent;
using Aml.Core.PublicTextReading.Digest;
using Aml.Services.Ports;

namespace Aml.Tests;

public sealed class FakeArticleFactReader(Func<string, TimeSpan, IReadOnlyList<ArticleFactClaim>?> answer) : IArticleFactReader
{
    public string Version => "test:prompt";

    public StageLimits Limits => FakeStageReader.LlmLimits;

    public ConcurrentQueue<(string Passages, TimeSpan Timeout)> Calls { get; } = [];

    public Task<IReadOnlyList<ArticleFactClaim>?> ReadAsync(string passages, TimeSpan timeout, CancellationToken ct)
    {
        Calls.Enqueue((passages, timeout));
        return Task.FromResult(answer(passages, timeout));
    }
}
