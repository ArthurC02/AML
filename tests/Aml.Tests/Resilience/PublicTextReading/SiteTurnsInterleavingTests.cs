using System.Collections.Concurrent;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Fetch;
using static Aml.Tests.Wait;

namespace Aml.Tests.Resilience.PublicTextReading;

[Resilience(typeof(BucketSiteTurns))]
public sealed class SiteTurnsInterleavingTests : SiteTurnsTestBase
{
    [Fact]
    public async Task In_every_interleaving_two_instances_requests_are_a_gap_apart()
    {
        const int Steps = 6;
        for (var schedule = 0; schedule < Math.Pow(3, Steps); schedule++)
        {
            int[] steps = [.. Enumerable.Range(0, Steps).Select(i => schedule / (int)Math.Pow(3, i) % 3)];
            var sent = await Task.Run(() => InterleavedAsync(steps), Ct);

            Assert.Equal(4, sent.Count);
            Assert.All(sent.Order().Zip(sent.Order().Skip(1)), pair => Assert.True(pair.Second - pair.First >= Second, $"schedule {schedule}: {string.Join(", ", sent.Order())}"));
        }
    }

    private static async Task<IReadOnlyCollection<DateTimeOffset>> InterleavedAsync(int[] schedule)
    {
        using var race = new Race();
        foreach (var step in schedule) race.Take(step);
        await race.EndAsync();
        return race.Sent;
    }

    private sealed class Race : IDisposable
    {
        private readonly ManualTimeProvider _clock = new(T0);
        private readonly CloudStandIn _cloud;
        private readonly Stepped[] _instances;
        private readonly Task[] _work;

        public ConcurrentQueue<DateTimeOffset> Sent { get; } = new();

        public Race()
        {
            _cloud = new CloudStandIn(_clock);
            _instances = [new Stepped(_cloud), new Stepped(_cloud)];
            _work = [.. _instances.Select(TwiceAsync)];
        }

        private async Task TwiceAsync(Stepped instance)
        {
            var turns = new BucketSiteTurns(new GoogleApi(new HttpClient(instance, disposeHandler: false), _cloud, _clock), Settings, _clock);
            for (var turn = 0; turn < 2; turn++)
            {
                Assert.True(await turns.TakeAsync(Site, Second, gapKnown: true, Ct));
                Sent.Enqueue(_clock.GetUtcNow());
            }
        }

        private void Quiet() => Assert.True(SpinWait.SpinUntil(() => _work.Count(w => w.IsCompleted) + _instances.Count(i => i.Waiting) + _clock.TimersPending >= 2, Hang));

        public void Take(int step)
        {
            Quiet();
            if (step == 2) _clock.Advance(TimeSpan.FromMilliseconds(300));
            else _instances[step].Let();
        }

        public async Task EndAsync()
        {
            while (_work.Any(w => !w.IsCompleted))
            {
                Quiet();
                if (_instances.Any(i => i.Waiting)) _instances.First(i => i.Waiting).Let();
                else _clock.Advance(TimeSpan.FromMilliseconds(100));
            }
            await Task.WhenAll(_work);
        }

        public void Dispose()
        {
            Array.ForEach(_instances, i => i.Dispose());
            _cloud.Dispose();
        }
    }

    private sealed class Stepped(CloudStandIn cloud) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _cloud = new(cloud, disposeHandler: false);
        private TaskCompletionSource? _held;

        public bool Waiting => Volatile.Read(ref _held) is not null;

        public void Let() => Interlocked.Exchange(ref _held, null)?.SetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var held = new TaskCompletionSource();
            Volatile.Write(ref _held, held);
            await held.Task;
            return await _cloud.SendAsync(request, cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _cloud.Dispose();
            base.Dispose(disposing);
        }
    }
}
