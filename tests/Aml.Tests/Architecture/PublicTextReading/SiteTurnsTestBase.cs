using Aml.Infra.PublicTextReading.GoogleCloud.Fetch;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;

namespace Aml.Tests.Architecture.PublicTextReading;

public abstract class SiteTurnsTestBase : IDisposable
{
    protected const string Site = "news.example.test";
    protected static readonly DateTimeOffset T0 = new(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);
    protected static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    protected static readonly TimeSpan Hang = TimeSpan.FromSeconds(10);
    protected static readonly CloudDocumentSettings Settings = new("bucket-1");

    protected readonly ManualTimeProvider _clock = new(T0);
    protected readonly CloudStandIn _cloud;

    protected SiteTurnsTestBase() => _cloud = new CloudStandIn(_clock);

    public void Dispose()
    {
        _cloud.Dispose();
        GC.SuppressFinalize(this);
    }

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected BucketSiteTurns Instance() => new(_cloud.Api(), Settings, _clock);

    protected async Task RunAsync(TimeSpan step, params Task[] work)
    {
        while (work.Any(w => !w.IsCompleted))
        {
            Assert.True(SpinWait.SpinUntil(() => work.Count(w => w.IsCompleted) + _clock.TimersPending >= work.Length, Hang));
            _clock.Advance(step);
        }
        await Task.WhenAll(work);
    }
}
