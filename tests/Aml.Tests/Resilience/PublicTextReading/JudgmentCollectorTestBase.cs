using Aml.Core.PublicTextReading.Lookups;
using Aml.Services.Ports;

namespace Aml.Tests.Resilience.PublicTextReading;

public abstract class JudgmentCollectorTestBase : IDisposable
{
    protected readonly JudgmentWorld _world = new();

    public void Dispose()
    {
        _world.Dispose();
        GC.SuppressFinalize(this);
    }

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected static DateOnly December(int day) => new(2026, 12, day);

    protected static (DateOnly, DateOnly, int)? Covered(int from, int through, int notRead = 0) => (December(from), December(through), notRead);

    protected static (DateOnly, DateOnly, int)? Of(JudgmentCoverage? coverage) => coverage is null ? null : (coverage.From, coverage.Through, coverage.NotRead);

    protected async Task<((DateOnly, DateOnly, int)?, int)> SettledAsync() => await _world.CollectAsync() is var run ? (Of(run.Coverage), run.Waiting) : default;

    protected void Changed(int day, params string[] ids) => _world.Server.Changed[$"2026-12-{day:00}"] = ids;

    protected void Published(params string[] ids)
    {
        foreach (var id in ids) _world.Server.Texts[id] = JudgmentWorld.Text;
    }

    protected sealed class Parts(IJudgmentDocuments store, Func<int, Task> each) : IJudgmentDocuments
    {
        public List<int> Given { get; } = [];

        public List<int> Asked { get; } = [];

        public Action WhenAsked { get; init; } = () => { };

        public async Task<int> QueueAsync(IReadOnlyList<JudgmentRequest> judgments, DateTimeOffset changedBefore, CancellationToken ct)
        {
            Given.Add(judgments.Count);
            await each(Given.Count);
            return await store.QueueAsync(judgments, changedBefore, ct);
        }

        public Task<IReadOnlyList<JudgmentStanding>> StandingAsync(IReadOnlyList<JudgmentId> judgments, CancellationToken ct)
        {
            Asked.Add(judgments.Count);
            WhenAsked();
            return store.StandingAsync(judgments, ct);
        }
    }
}
