using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Platform.PublicTextReading;

public sealed class DocumentLines(Stream body, IReadOnlyList<string> documentIds, TimeProvider clock)
{
    private static readonly byte[] NewLine = "\n"u8.ToArray();

    private readonly List<string> _asked = documentIds.Distinct(StringComparer.Ordinal).ToList();
    private readonly HashSet<string> _yielded = new(StringComparer.Ordinal);

    public async Task WriteAsync(IAsyncEnumerable<SettledDocument> documents, CancellationToken ct)
    {
        await NoDocumentsAsync(ct).ConfigureAwait(false);
        await SettledDocumentsAsync(documents, ct).ConfigureAwait(false);
        await LineAsync(body, DocumentsEnd.Of(Unanswered()), ct).ConfigureAwait(false);
    }

    private async Task NoDocumentsAsync(CancellationToken ct)
    {
        foreach (var id in _asked.Where(id => !DocumentId.TryParse(id, out _)))
        {
            _yielded.Add(id);
            await LineAsync(body, new DocumentLine(id, null), ct).ConfigureAwait(false);
        }
    }

    private async Task SettledDocumentsAsync(IAsyncEnumerable<SettledDocument> documents, CancellationToken ct)
    {
        using var reading = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var settling = new Settling(documents, reading);
        await using var scope = settling.ConfigureAwait(false);
        while (await NextAsync(settling.Next, ct).ConfigureAwait(false))
        {
            var line = new DocumentLine(settling.Current.DocumentId.ToString(), settling.Current.Record);
            _yielded.Add(line.DocumentId);
            await LineAsync(body, line, ct).ConfigureAwait(false);
            settling.Advance();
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
            await LineAsync(body, new DocumentsWaiting(Unanswered()), ct).ConfigureAwait(false);
            return false;
        }
        await beat.CancelAsync().ConfigureAwait(false);
        return true;
    }

    private List<string> Unanswered() => [.. _asked.Where(id => !_yielded.Contains(id))];

    private sealed class Settling : IAsyncDisposable
    {
        private readonly CancellationTokenSource _reading;
        private readonly IAsyncEnumerator<SettledDocument> _settled;

        public Settling(IAsyncEnumerable<SettledDocument> documents, CancellationTokenSource reading)
        {
            _reading = reading;
            _settled = documents.GetAsyncEnumerator(_reading.Token);
            Next = _settled.MoveNextAsync().AsTask();
        }

        public Task<bool> Next { get; private set; }

        public SettledDocument Current => _settled.Current;

        public void Advance() => Next = _settled.MoveNextAsync().AsTask();

        public async ValueTask DisposeAsync()
        {
            await _reading.CancelAsync().ConfigureAwait(false);
            await Next.ContinueWith(static _ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default).ConfigureAwait(false);
            await _settled.DisposeAsync().ConfigureAwait(false);
        }
    }

    public static async Task LineAsync<T>(Stream body, T line, CancellationToken ct)
    {
        await JsonSerializer.SerializeAsync(body, line, AmlJson.Options, ct).ConfigureAwait(false);
        await body.WriteAsync(NewLine, ct).ConfigureAwait(false);
        await body.FlushAsync(ct).ConfigureAwait(false);
    }
}
