using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Services.Search;

public sealed record SearchOptions
{
    public int MaxQueries { get; init; } = 4;

    public TimeSpan MaxWait { get; init; } = TimeSpan.FromMinutes(60);

    public TimeSpan DocumentWait { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan LongestRun(BatchOptions batch)
    {
        var uncounted = 2 + batch.MaxReleases;
        var seconds = MaxWait.TotalSeconds + uncounted * batch.Timeout.TotalSeconds + batch.MaxAttempts * batch.Lease.TotalSeconds
            + batch.RetryDelay.TotalSeconds * Math.Pow(2, batch.MaxAttempts - 1) + (uncounted + batch.MaxAttempts) * batch.PollInterval.TotalSeconds;
        return TimeSpan.FromSeconds(Math.Min(seconds, TimeSpan.MaxValue.TotalSeconds / 2));
    }

    public void Validate(BatchOptions batch, bool searches)
    {
        if (MaxQueries < 0) throw new InvalidOperationException("Search:MaxQueries must not be negative.");
        DocumentReceiving.ValidateWaits(MaxWait, DocumentWait, batch.Timeout, "Search");
        if (searches && LongestRun(batch) is var longest && longest > DocumentReceiver.TransientFor)
            throw new InvalidOperationException($"A search run can need its pages for {longest.TotalMinutes:0.#} minutes, and they are held for {DocumentReceiver.TransientFor.TotalMinutes:0}: lower "
                + "Search:MaxWaitMinutes, Batch:Timeout, Batch:Lease, Batch:MaxAttempts, Batch:MaxReleases, Batch:RetryDelay or Batch:PollInterval.");
        if (DocumentWait > TimeSpan.Zero && MaxQueries * SearchQueries.ResultsPerQuery > IPublicDocuments.MaxWaitedDocumentIds)
            throw new InvalidOperationException($"Search:MaxQueries may keep more pages than one wait reads ({IPublicDocuments.MaxWaitedDocumentIds}): lower it to "
                + $"{IPublicDocuments.MaxWaitedDocumentIds / SearchQueries.ResultsPerQuery} at most, or set Search:DocumentWaitSeconds to 0.");
    }
}
