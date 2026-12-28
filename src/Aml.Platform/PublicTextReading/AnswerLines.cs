using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Contracts.PublicTextReading;

namespace Aml.Platform.PublicTextReading;

public sealed class AnswerLines(Stream body, IReadOnlyList<string> keys, TimeProvider clock)
{
    private static readonly byte[] NewLine = "\n"u8.ToArray();

    private readonly List<string> _asked = keys.Distinct(StringComparer.Ordinal).ToList();
    private readonly HashSet<string> _answered = new(StringComparer.Ordinal);

    public async Task WriteAsync<TLine>(IAsyncEnumerable<TLine> lines, Func<TLine, string> keyOf, CancellationToken ct)
    {
        await ComingAsync(lines, keyOf, ct).ConfigureAwait(false);
        await LineAsync(LinesEnd.Of(Unanswered()), ct).ConfigureAwait(false);
    }

    private async Task ComingAsync<TLine>(IAsyncEnumerable<TLine> lines, Func<TLine, string> keyOf, CancellationToken ct)
    {
        using var reading = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var coming = new Coming<TLine>(lines, reading);
        await using var scope = coming.ConfigureAwait(false);
        while (await NextAsync(coming.Next, ct).ConfigureAwait(false))
        {
            _answered.Add(keyOf(coming.Current));
            await LineAsync(coming.Current, ct).ConfigureAwait(false);
            coming.Advance();
        }
    }

    private async Task<bool> NextAsync(Task<bool> next, CancellationToken ct)
    {
        while (!await CameOrBeatAsync(next, ct).ConfigureAwait(false)) { }
        return await next.ConfigureAwait(false);
    }

    private async Task<bool> CameOrBeatAsync(Task<bool> next, CancellationToken ct)
    {
        using var beat = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = Task.Delay(GetDocumentsRequest.HeartbeatInterval, clock, beat.Token);
        if (await Task.WhenAny(next, heartbeat).ConfigureAwait(false) == heartbeat)
        {
            await heartbeat.ConfigureAwait(false);
            await LineAsync(new LinesWaiting(Unanswered()), ct).ConfigureAwait(false);
            return false;
        }
        await beat.CancelAsync().ConfigureAwait(false);
        return true;
    }

    private List<string> Unanswered() => [.. _asked.Where(key => !_answered.Contains(key))];

    private sealed class Coming<TLine> : IAsyncDisposable
    {
        private readonly CancellationTokenSource _reading;
        private readonly IAsyncEnumerator<TLine> _lines;

        public Coming(IAsyncEnumerable<TLine> lines, CancellationTokenSource reading)
        {
            _reading = reading;
            _lines = lines.GetAsyncEnumerator(_reading.Token);
            Next = _lines.MoveNextAsync().AsTask();
        }

        public Task<bool> Next { get; private set; }

        public TLine Current => _lines.Current;

        public void Advance() => Next = _lines.MoveNextAsync().AsTask();

        public async ValueTask DisposeAsync()
        {
            await _reading.CancelAsync().ConfigureAwait(false);
            await Next.ContinueWith(static _ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default).ConfigureAwait(false);
            await _lines.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async Task LineAsync<T>(T line, CancellationToken ct)
    {
        await JsonSerializer.SerializeAsync(body, line, AmlJson.Options, ct).ConfigureAwait(false);
        await body.WriteAsync(NewLine, ct).ConfigureAwait(false);
        await body.FlushAsync(ct).ConfigureAwait(false);
    }
}
