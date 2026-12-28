using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Facts;

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected services: the index, the collection's progress, the clock and who is told of a read")]
public sealed class FreshPersonIndex(PersonIndex table, IJudgmentProgress collection, TimeProvider clock, Action<KeyedDocuments?, Exception?> observe) : IPersonIndex, IDisposable
{
    private sealed record Read(KeyedDocuments Documents, DateTimeOffset At, JudgmentCoverage? Judgments);

    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);

    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private Task<Read>? _read;
    private DateTimeOffset _readAt;

    public async Task<FoundPages> FindAsync(IReadOnlyList<string> keys, IReadOnlyCollection<DocumentSource> sources, CancellationToken ct)
    {
        var (documents, at, judgments) = await Current().WaitAsync(ct).ConfigureAwait(false);
        return new(documents.Find(keys, sources), documents.Skipped == 0, at, judgments);
    }

    private Task<Read> Current()
    {
        _gate.Wait();
        try
        {
            var now = clock.GetUtcNow();
            (_read, _readAt) = _read is { } read && StillServes(read, now) ? (read, _readAt) : (Task.Run(() => ReadAsync(now)), now);
            return _read;
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool StillServes(Task<Read> read, DateTimeOffset now) => now - _readAt <= (read.IsCompleted ? MaxAge : Limit) && !read.IsFaulted;

    private async Task<Read> ReadAsync(DateTimeOffset at)
    {
        using var limit = new CancellationTokenSource(Limit, clock);
        try
        {
            var (progress, _) = await collection.ReadAsync(limit.Token).ConfigureAwait(false);
            var documents = await table.ReadAsync(limit.Token).ConfigureAwait(false);
            observe(documents, null);
            return new(documents, at, progress?.Covered);
        }
        catch (Exception e)
        {
            observe(null, e);
            throw new PersonIndexUnavailableException(e);
        }
    }

    public void Dispose() => _gate.Dispose();
}
