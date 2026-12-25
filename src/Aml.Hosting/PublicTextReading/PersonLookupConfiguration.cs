using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.PublicTextReading;

public static class PersonLookupConfiguration
{
    /// <summary>The host registers <see cref="GoogleApi"/>, <see cref="IPageStore"/> and <see cref="IJudgmentCoverage"/>. A missing or bad setting stops the start.</summary>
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

/// <summary>The index as read at most <see cref="MaxAge"/> ago, else read anew by the lookup that needs it, which waits: a service with
/// no processor time between requests can keep none fresh in the background.</summary>
public sealed partial class FreshPersonIndex(PersonIndex table, IJudgmentCoverage coverage, TimeProvider clock, ILogger<FreshPersonIndex> log) : IPersonIndex, IDisposable
{
    private sealed record Read(KeyedPages Pages, DateTimeOffset At, JudgmentCoverage? Judgments);

    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);

    /// <summary>Of one read, below the 100 seconds the bank waits for its answer (deploy/onprem/bank.yaml).</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private Task<Read>? _read;
    private DateTimeOffset _readAt;

    public async Task<FoundPages> FindAsync(IReadOnlyList<string> keys, IReadOnlyCollection<DocumentSource> sources, CancellationToken ct)
    {
        var (pages, at, judgments) = await Current().WaitAsync(ct).ConfigureAwait(false);
        return new(pages.Find(keys, sources), pages.Skipped == 0, at, judgments);
    }

    // One read for all who wait, and none of them can end it.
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

    // An unfinished read past its limit stood still while no request was served, and ends as failed once it goes on.
    private bool StillServes(Task<Read> read) => clock.GetUtcNow() - _readAt <= (read.IsCompleted ? MaxAge : Limit) && !read.IsFaulted;

    // Its age counts from its start: a row written since may be missing.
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
            // The coverage first: read after, it could count a collection whose names this index was read too early to hold.
            var judgments = await coverage.GetAsync(limit.Token).ConfigureAwait(false);
            var pages = await table.ReadAsync(limit.Token).ConfigureAwait(false);
            WasRead(log, pages.Skipped == 0 ? LogLevel.Information : LogLevel.Warning, pages.Rows, pages.Skipped);
            return new(pages, at, judgments);
        }
        catch (Exception e)
        {
            NotRead(log, e);
            throw new PersonIndexUnavailableException(e);
        }
    }

    public void Dispose() => _gate.Dispose();

    [LoggerMessage(Message = "Person index read: {Rows} rows, {Skipped} skipped that could not be read")]
    private static partial void WasRead(ILogger logger, LogLevel level, int rows, int skipped);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Person index not read")]
    private static partial void NotRead(ILogger logger, Exception e);
}
