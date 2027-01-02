using Aml.Core.PublicTextReading;

namespace Aml.Tests;

internal sealed class FakeNewsStageReadings(Func<NewsStageRequest, NewsReading> answer) : INewsStageReadings
{
    public Func<NewsStageRequest, NewsReading> Answer { get; set; } = answer;

    public List<NewsStageRequest> Asked { get; } = [];

    public IEnumerable<string> AskedKeys => Asked.Select(r => r.ReadingKey);

    public int Calls { get; private set; }

    public IAsyncEnumerable<(string ReadingKey, NewsReading Reading)> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct)
    {
        Calls++;
        Asked.AddRange(requests);
        return requests.Each(Answer);
    }
}
