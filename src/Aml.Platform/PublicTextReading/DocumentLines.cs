using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Platform.PublicTextReading;

/// <summary>The heartbeat is the wire's, written here, so <c>PageReceiver.GetAllAsync</c> knows nothing of a connection.</summary>
public static class DocumentLines
{
    private static readonly byte[] NewLine = "\n"u8.ToArray();

    /// <summary>A failure ends the stream without its last line; a client gone stops the enumeration and the writing only.</summary>
    public static async Task WriteAsync(Stream body, IReadOnlyList<string> pageIds, IAsyncEnumerable<SettledPage> pages, TimeProvider clock, CancellationToken ct)
    {
        var answer = new Answer(body, pageIds.Distinct(StringComparer.Ordinal).ToList(), clock, ct);
        await answer.NoPagesAsync().ConfigureAwait(false);
        await SettledPagesAsync(answer, pages, ct).ConfigureAwait(false);
        await answer.EndAsync().ConfigureAwait(false);
    }

    private static async Task SettledPagesAsync(Answer answer, IAsyncEnumerable<SettledPage> pages, CancellationToken ct)
    {
        // Disposed after the settling, and also when the settling's construction throws.
        using var reading = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var settling = new Settling(pages, reading);
        await using var scope = settling.ConfigureAwait(false);
        while (await answer.NextAsync(settling.Next).ConfigureAwait(false))
        {
            await answer.PageAsync(settling.Current).ConfigureAwait(false);
            settling.Advance();
        }
    }

    /// <summary>The enumeration is cancelled on any way out, a failed write too, so it never holds the request to its wait.</summary>
    private sealed class Settling : IAsyncDisposable
    {
        private readonly CancellationTokenSource _reading;
        private readonly IAsyncEnumerator<SettledPage> _settled;

        public Settling(IAsyncEnumerable<SettledPage> pages, CancellationTokenSource reading)
        {
            _reading = reading;
            _settled = pages.GetAsyncEnumerator(_reading.Token);
            Next = _settled.MoveNextAsync().AsTask();
        }

        public Task<bool> Next { get; private set; }

        public SettledPage Current => _settled.Current;

        public void Advance() => Next = _settled.MoveNextAsync().AsTask();

        public async ValueTask DisposeAsync()
        {
            // The enumeration may still be running: cancelled and let finish before it is disposed.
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
                await heartbeat.ConfigureAwait(false); // a cancellation (the client gone) ends the writing here
                await LineAsync(body, new DocumentsWaiting(DocumentResponse.CurrentSchemaVersion, Unanswered()), ct).ConfigureAwait(false);
                return false;
            }
            await beat.CancelAsync().ConfigureAwait(false);
            return true;
        }

        public async Task PageAsync(SettledPage page)
        {
            _yielded.Add(page.PageId.ToString());
            await LineAsync(body, DocumentLine.Of(page), ct).ConfigureAwait(false);
        }

        /// <summary>The ids of another shape, which no page has: answered first, as asked.</summary>
        public async Task NoPagesAsync()
        {
            foreach (var id in asked.Where(id => !PageId.TryParse(id, out _)).ToList())
            {
                _yielded.Add(id);
                await LineAsync(body, DocumentLine.NoPage(id), ct).ConfigureAwait(false);
            }
        }

        public Task EndAsync() => LineAsync(body, new DocumentsEnd(DocumentResponse.CurrentSchemaVersion, true, Unanswered()), ct);

        private List<string> Unanswered() => [.. asked.Where(id => !_yielded.Contains(id))];
    }

    private static async Task LineAsync<T>(Stream body, T line, CancellationToken ct)
    {
        await JsonSerializer.SerializeAsync(body, line, AmlJson.Options, ct).ConfigureAwait(false);
        await body.WriteAsync(NewLine, ct).ConfigureAwait(false);
        await body.FlushAsync(ct).ConfigureAwait(false);
    }
}
