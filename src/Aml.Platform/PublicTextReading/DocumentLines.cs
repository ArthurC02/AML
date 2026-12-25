using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Platform.PublicTextReading;

public static class DocumentLines
{
    private static readonly byte[] NewLine = "\n"u8.ToArray();

    public static async Task WriteAsync(Stream body, IReadOnlyList<string> documentIds, IAsyncEnumerable<SettledDocument> documents, TimeProvider clock, CancellationToken ct)
    {
        var answer = new Answer(body, documentIds.Distinct(StringComparer.Ordinal).ToList(), clock, ct);
        await answer.NoDocumentsAsync().ConfigureAwait(false);
        await SettledDocumentsAsync(answer, documents, ct).ConfigureAwait(false);
        await answer.EndAsync().ConfigureAwait(false);
    }

    private static async Task SettledDocumentsAsync(Answer answer, IAsyncEnumerable<SettledDocument> documents, CancellationToken ct)
    {
        using var reading = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var settling = new Settling(documents, reading);
        await using var scope = settling.ConfigureAwait(false);
        while (await answer.NextAsync(settling.Next).ConfigureAwait(false))
        {
            await answer.DocumentAsync(settling.Current).ConfigureAwait(false);
            settling.Advance();
        }
    }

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

    private sealed class Answer(Stream body, List<string> asked, TimeProvider clock, CancellationToken ct)
    {
        private readonly HashSet<string> _yielded = new(StringComparer.Ordinal);

        public async Task<bool> NextAsync(Task<bool> next)
        {
            while (!await CameOrBeatAsync(next).ConfigureAwait(false)) { }
            return await next.ConfigureAwait(false);
        }

        private async Task<bool> CameOrBeatAsync(Task<bool> next)
        {
            using var beat = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var heartbeat = Task.Delay(GetDocumentsRequest.HeartbeatInterval, clock, beat.Token);
            if (await Task.WhenAny(next, heartbeat).ConfigureAwait(false) == heartbeat)
            {
                await heartbeat.ConfigureAwait(false);
                await LineAsync(body, new DocumentsWaiting(DocumentResponse.CurrentSchemaVersion, Unanswered()), ct).ConfigureAwait(false);
                return false;
            }
            await beat.CancelAsync().ConfigureAwait(false);
            return true;
        }

        public async Task DocumentAsync(SettledDocument document)
        {
            _yielded.Add(document.DocumentId.ToString());
            await LineAsync(body, DocumentLine.Of(document), ct).ConfigureAwait(false);
        }

        public async Task NoDocumentsAsync()
        {
            foreach (var id in asked.Where(id => !DocumentId.TryParse(id, out _)).ToList())
            {
                _yielded.Add(id);
                await LineAsync(body, DocumentLine.NoDocument(id), ct).ConfigureAwait(false);
            }
        }

        public Task EndAsync() => LineAsync(body, DocumentsEnd.Of(Unanswered()), ct);

        private List<string> Unanswered() => [.. asked.Where(id => !_yielded.Contains(id))];
    }

    public static async Task LineAsync<T>(Stream body, T line, CancellationToken ct)
    {
        await JsonSerializer.SerializeAsync(body, line, AmlJson.Options, ct).ConfigureAwait(false);
        await body.WriteAsync(NewLine, ct).ConfigureAwait(false);
        await body.FlushAsync(ct).ConfigureAwait(false);
    }
}
