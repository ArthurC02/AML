using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;

namespace Aml.Platform.PublicTextReading;

/// <summary>The heartbeat is the wire's, written here, so <c>PageReceiver.GetAllAsync</c> knows nothing of a connection.</summary>
public static class DocumentLines
{
    private static readonly byte[] NewLine = "\n"u8.ToArray();

    /// <summary>A failure ends the stream without its last line; a client gone stops the enumeration and the writing only.</summary>
    public static async Task WriteAsync(Stream body, IReadOnlyList<string> pageIds, IAsyncEnumerable<SettledPage> pages, TimeProvider clock, CancellationToken ct)
    {
        var answer = new Answer(body, pageIds.Distinct(StringComparer.Ordinal).ToList(), clock, ct);
        // The enumeration is cancelled on any way out, a failed write too, so it never holds the request to its wait.
        using var reading = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var settled = pages.GetAsyncEnumerator(reading.Token);
        var next = settled.MoveNextAsync().AsTask();
        try
        {
            while (await answer.NextAsync(next).ConfigureAwait(false))
            {
                await answer.PageAsync(settled.Current).ConfigureAwait(false);
                next = settled.MoveNextAsync().AsTask();
            }
        }
        finally
        {
            // The enumeration may still be running: cancelled and let finish before it is disposed.
            await reading.CancelAsync().ConfigureAwait(false);
            await next.ContinueWith(static _ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default).ConfigureAwait(false);
            await settled.DisposeAsync().ConfigureAwait(false);
        }
        await answer.EndAsync().ConfigureAwait(false);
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
            _yielded.Add(page.PageId);
            await LineAsync(body, DocumentLine.Of(page), ct).ConfigureAwait(false);
        }

        public Task EndAsync() => LineAsync(body, new DocumentsEnd(DocumentResponse.CurrentSchemaVersion, true, Unanswered()), ct);

        private List<string> Unanswered() => [.. asked.Where(id => !_yielded.Contains(id))];
    }

    private static async Task LineAsync<T>(Stream body, T line, CancellationToken ct)
    {
        await JsonSerializer.SerializeAsync(body, line, CaseJson.Options, ct).ConfigureAwait(false);
        await body.WriteAsync(NewLine, ct).ConfigureAwait(false);
        await body.FlushAsync(ct).ConfigureAwait(false);
    }
}
