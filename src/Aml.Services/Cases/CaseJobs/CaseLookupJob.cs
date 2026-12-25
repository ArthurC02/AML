using System.Text.Json;
using Aml.Contracts.Cases;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Host;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Services.Cases.CaseJobs;

/// <summary>The LOOK_UP_JUDGMENTS job's payload: never a name or anything else of the customer.</summary>
public sealed record LookupJob(LookupId LookupId);

public sealed record JudgmentLookupOptions
{
    /// <summary>JudgmentLookup:MaxJudgments; the judgments one lookup adds to a Case at most, the next ones left to the next lookup.</summary>
    public int MaxJudgments { get; init; } = 100;

    public void Validate()
    {
        if (MaxJudgments is < 1 or > IReceivedPages.MaxWaitedPageIds)
            throw new InvalidOperationException($"JudgmentLookup:MaxJudgments must be 1 to {IReceivedPages.MaxWaitedPageIds}.");
    }
}

public sealed class CaseLookupJob(IJudgmentLookupStore store, IReceivedPages documents, ICaseStore cases, CaseService analyses, ICaseInputFiles caseFiles,
    JudgmentLookupOptions options, TimeProvider clock, IJudgmentLookup? judgments = null) : IJobHandler
{
    public string JobType => JobTypes.LookUpJudgments;

    public bool Configured => judgments is not null;

    /// <summary>Null for a Case unknown or without an analysis.</summary>
    public async Task<JudgmentLookupRun?> SubmitAsync(CaseId caseId, CancellationToken ct)
    {
        if (!Configured) throw new InvalidOperationException("No judgment lookup is configured.");
        if (await cases.GetAsync(caseId, ct).ConfigureAwait(false) is not { CurrentRevision: > 0 } basis) return null;
        var lookupId = new LookupId(Guid.NewGuid().ToString());
        var job = new NewJob(new JobId(Guid.CreateVersion7().ToString()), JobType, new BatchId(Guid.CreateVersion7().ToString()), new IdempotencyKey($"{JobType}:{lookupId}"),
            JsonSerializer.Serialize(new LookupJob(lookupId), AmlJson.Options));
        var run = new JudgmentLookupRun(lookupId, caseId, LookupRunStatus.Queued, null, job.JobId, job.BatchId, clock.GetUtcNow(), basis.CurrentRevision);
        await store.QueueAsync(run, job, ct).ConfigureAwait(false);
        return run;
    }

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (!Configured) return new JobOutcome.DeadLetter(JobOutcome.JobNotOnThisHost);
        if (JobPayload.Read<LookupJob>(attempt.Payload) is not { LookupId: not null } job) return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        using var activity = AmlTelemetry.Source.StartActivity("LookUpJudgments");
        activity?.SetTag("aml.lookup_id", job.LookupId.ToString());
        var run = await store.GetAsync(job.LookupId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Lookup {job.LookupId} is not stored");
        if (run.Status is not (LookupRunStatus.Completed or LookupRunStatus.NotSupported)) run = await CompleteAsync(run, attempt, ct).ConfigureAwait(false);
        return new JobOutcome.Done(run.CaseId, run.Revision);
    }

    public JobOutcome? Outcome(Exception e) => CasePageReanalysis.Outcome(e);

    private async Task<JudgmentLookupRun> CompleteAsync(JudgmentLookupRun run, JobAttempt attempt, CancellationToken ct)
    {
        var (basis, files) = await CasePageReanalysis.ReadCaseAsync(cases, run.CaseId, ct).ConfigureAwait(false);
        var (result, revision) = await WrittenAsync(run, basis.CurrentRevision, ct).ConfigureAwait(false) ?? await LookUpAsync(run.LookupId, basis, files, attempt, ct).ConfigureAwait(false);
        run = run with
        {
            Status = result.IsBecause(JudgmentLookupGap.SubjectKindNotSupported) ? LookupRunStatus.NotSupported : LookupRunStatus.Completed,
            CompletedAt = clock.GetUtcNow(),
            Revision = revision,
            Result = result,
        };
        await attempt.BeforeWrite().ConfigureAwait(false);
        return await store.SaveAsync(run, attempt.LeaseOwner, ct).ConfigureAwait(false) ? run : throw new InvalidOperationException($"Lookup {run.LookupId}: its job lost its lease");
    }

    private async Task<(JudgmentLookup, int?)?> WrittenAsync(JudgmentLookupRun run, int current, CancellationToken ct) =>
        await CasePageReanalysis.WrittenAsync(cases, run.CaseId, run.BasisRevision, current, a => a.Result.JudgmentLookup?.LookupId == run.LookupId, ct).ConfigureAwait(false)
            is { } written ? (written.Analysis.Result.JudgmentLookup!, written.Revision) : null;

    private async Task<(JudgmentLookup, int?)> LookUpAsync(LookupId lookupId, Core.Cases.State.CaseRecord basis, IReadOnlyDictionary<string, string> files, JobAttempt attempt,
        CancellationToken ct)
    {
        var (result, read) = await FindAsync(lookupId, caseFiles.Read(files), ct).ConfigureAwait(false);
        var revision = await CasePageReanalysis.ReanalyzeAsync(analyses, caseFiles, basis, files, Updated(files, result, read),
            attempt.BeforeWrite, attempt.LastAttempt, ct).ConfigureAwait(false);
        return (result, revision);
    }

    private async Task<(JudgmentLookup Result, Dictionary<PageId, string?> Read)> FindAsync(LookupId lookupId, CaseInput input, CancellationToken ct)
    {
        var heldIds = (input.Pages ?? []).Select(p => p.JudgmentId).OfType<JudgmentId>().ToHashSet();
        HashSet<PageId> held = [.. heldIds.Select(DocumentKeys.PageOf)];
        // The platform refuses a legal person (422): nothing of one is sent.
        var query = input.Subject.IsEntity ? null : JudgmentQuery.Of(input.Subject, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
        if (query is not { NameForms.Count: > 0 })
            return (JudgmentLookup.NotAsked(lookupId, query is null ? JudgmentLookupGap.SubjectKindNotSupported : JudgmentLookupGap.NameNotSent),
                await ReadAsync([], held, ct).ConfigureAwait(false));
        var found = await judgments!.FindAsync(query.NameForms, query.BirthYear, heldIds, options.MaxJudgments, ct).ConfigureAwait(false);
        var read = await ReadAsync([.. found.Judgments.Select(DocumentKeys.PageOf)], held, ct).ConfigureAwait(false);
        // One held and not readable now stays pinned as the Case has it.
        List<LookedUpJudgment> looked = [.. found.Judgments.Select(id => (Id: id, Page: DocumentKeys.PageOf(id)))
            .Select(j => new LookedUpJudgment(j.Id, j.Page, read.TryGetValue(j.Page, out var file) ? file is not null : held.Contains(j.Page)))];
        var notChecked = looked.Exists(j => read.GetValueOrDefault(j.PageId) is null) ? found.Incomplete.Append(LookupIncompleteness.PageNotRead) : found.Incomplete;
        return (JudgmentLookup.Of(lookupId, query.EveryNameSent ? null : JudgmentLookupGap.NameNotSent, notChecked, found.Coverage, found.LeftOut, looked), read);
    }

    // The file of each judgment found and read, made as it comes so that no text is held twice; null for a document, found or held, that is gone.
    private async Task<Dictionary<PageId, string?>> ReadAsync(HashSet<PageId> found, IEnumerable<PageId> held, CancellationToken ct)
    {
        var read = new Dictionary<PageId, string?>();
        var settled = documents.GetAllAsync([.. found.Union(held)], TimeSpan.Zero, ct).Where(d => d.Page is null || (d.Page.Status == PageStatus.Read && found.Contains(d.PageId)));
        await foreach (var (id, page) in settled.ConfigureAwait(false)) read[id] = page is null ? null : PageSnapshots.Write(page);
        return read;
    }

    // A judgment gone leaves under a received page's name too: the client can name a judgment by its page id.
    // The lookup's file names the run that wrote the revision, so it is kept only when nothing else changed either.
    private static Dictionary<string, string> Updated(IReadOnlyDictionary<string, string> files, JudgmentLookup result, Dictionary<PageId, string?> read)
    {
        var gone = read.Where(r => r.Value is null).SelectMany(r => new[] { PageSnapshots.JudgmentFileName(r.Key), PageSnapshots.FileName(r.Key) }).ToHashSet(StringComparer.Ordinal);
        var updated = files.Where(f => !gone.Contains(f.Key)).ToDictionary(f => f.Key, f => f.Value);
        foreach (var (id, file) in read.Where(r => r.Value is not null)) updated[PageSnapshots.JudgmentFileName(id)] = file!;
        if (!CasePageReanalysis.Same(files, updated) || JudgmentLookupFile.In(files)?.StillHoldsAfter(result) != true) updated[JudgmentLookupFile.FileName] = JudgmentLookupFile.Write(result);
        return updated;
    }
}
