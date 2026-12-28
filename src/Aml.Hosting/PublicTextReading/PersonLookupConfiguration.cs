using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Lookups;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.PublicTextReading;

public static class PersonLookupConfiguration
{
    public static void AddPersonLookup(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("GoogleCloud");
        services.TryAddSingleton(FactStoreSettings.Read(section["Project"], section["Dataset"], section["Location"]));
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<PersonIndex>();
        services.AddSingleton<IPersonIndex, FreshPersonIndex>();
        services.AddSingleton<PersonLookup>();
    }
}

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected services: the index, its coverage, clock and log")]
public sealed partial class FreshPersonIndex(PersonIndex table, IJudgmentCoverage coverage, TimeProvider clock, ILogger<FreshPersonIndex> log) : IPersonIndex, IDisposable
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
            return _read is { } read && StillServes(read) ? read : Started();
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool StillServes(Task<Read> read) => clock.GetUtcNow() - _readAt <= (read.IsCompleted ? MaxAge : Limit) && !read.IsFaulted;

    private Task<Read> Started()
    {
        var at = _readAt = clock.GetUtcNow();
        return _read = Task.Run(() => ReadAsync(at));
    }

    private async Task<Read> ReadAsync(DateTimeOffset at)
    {
        using var limit = new CancellationTokenSource(Limit, clock);
        try
        {
            var judgments = await coverage.GetAsync(limit.Token).ConfigureAwait(false);
            var documents = await table.ReadAsync(limit.Token).ConfigureAwait(false);
            WasRead(documents.Skipped == 0 ? LogLevel.Information : LogLevel.Warning, documents.Rows, documents.Skipped);
            return new(documents, at, judgments);
        }
        catch (Exception e)
        {
            NotRead(e);
            throw new PersonIndexUnavailableException(e);
        }
    }

    public void Dispose() => _gate.Dispose();

    [LoggerMessage(Message = "Person index read: {Rows} rows, {Skipped} skipped that could not be read")]
    private partial void WasRead(LogLevel level, int rows, int skipped);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Person index not read")]
    private partial void NotRead(Exception e);
}
