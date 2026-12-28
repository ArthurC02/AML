using System.Text.Json;
using Aml.Contracts.Cases;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Host;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Services.Cases.CaseJobs;

public sealed record LookupJob(LookupId LookupId);

public sealed record JudgmentLookupOptions
{
    public int MaxJudgments { get; init; } = 100;

    public void Validate()
    {
        if (MaxJudgments is < 1 or > IPublicDocuments.MaxWaitedDocumentIds)
            throw new InvalidOperationException($"JudgmentLookup:MaxJudgments must be 1 to {IPublicDocuments.MaxWaitedDocumentIds}.");
    }
}

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected services of one job, each used by it")]
public sealed class CaseLookupJob(IJudgmentLookupStore store, IPublicDocuments documents, CaseDocumentReanalysis reanalysis,
    ICaseInputFiles caseFiles, JudgmentLookupOptions options, SourceWait wait, TimeProvider clock, IJudgmentLookup judgments) : IJobHandler
{
    public string JobType => JobTypes.LookUpJudgments;

    public async Task<JudgmentLookupRun?> SubmitAsync(CaseId caseId, CancellationToken ct)
    {
        if (await reanalysis.AnalyzedCaseAsync(caseId, ct).ConfigureAwait(false) is not { } basis) return null;
        return await QueueAsync(new(Guid.NewGuid().ToString()), basis, ct).ConfigureAwait(false);
    }

    internal async Task<JudgmentLookupRun> QueueAsync(LookupId lookupId, CaseRecord basis, CancellationToken ct)
    {
        if (await store.GetAsync(lookupId, ct).ConfigureAwait(false) is { } queued) return queued;
        var job = new NewJob(new JobId(Guid.CreateVersion7().ToString()), JobType, new BatchId(Guid.CreateVersion7().ToString()), new IdempotencyKey($"{JobType}:{lookupId}"),
            JsonSerializer.Serialize(new LookupJob(lookupId), AmlJson.Options));
        var run = new JudgmentLookupRun(lookupId, basis.CaseId, LookupRunStatus.Queued, null, job.JobId, job.BatchId, clock.GetUtcNow(), basis.CurrentRevision);
        await store.QueueAsync(run, job, ct).ConfigureAwait(false);
        return run;
    }

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (JobPayload.Read<LookupJob>(attempt.Payload) is not { LookupId: not null } job) return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        using var activity = AmlTelemetry.Source.StartActivity("LookUpJudgments");
        activity?.SetTag("aml.lookup_id", job.LookupId.ToString());
        var run = await store.GetAsync(job.LookupId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Lookup {job.LookupId} is not stored");
        if (run.Status is LookupRunStatus.Completed or LookupRunStatus.NotSupported) return new JobOutcome.Done(run.CaseId, run.Revision);
        var basis = await reanalysis.BasisAsync(run.CaseId, ct).ConfigureAwait(false);
        var (result, revision) = await WrittenAsync(run, basis, ct).ConfigureAwait(false) ?? await LookUpAsync(run, basis, attempt, ct).ConfigureAwait(false);
        run = run with
        {
            Status = result.IsBecause(JudgmentLookupGap.SubjectKindNotSupported) ? LookupRunStatus.NotSupported : LookupRunStatus.Completed,
            CompletedAt = clock.GetUtcNow(),
            Revision = revision,
            Result = result,
        };
        await attempt.BeforeWrite().ConfigureAwait(false);
        if (!await store.SaveAsync(run, attempt.LeaseOwner, ct).ConfigureAwait(false)) throw new InvalidOperationException($"Lookup {run.LookupId}: its job lost its lease");
        return new JobOutcome.Done(run.CaseId, revision);
    }

    public JobOutcome? Outcome(Exception e) => CaseDocumentReanalysis.Outcome(e);

    private async Task<(JudgmentLookup, int?)?> WrittenAsync(JudgmentLookupRun run, CaseBasis basis, CancellationToken ct) =>
        await reanalysis.WrittenAsync(basis, run.BasisRevision, a => a.Result.JudgmentLookup?.LookupId == run.LookupId, ct).ConfigureAwait(false)
            is { } written ? (written.Result.JudgmentLookup!, written.Revision) : null;

    private async Task<(JudgmentLookup, int?)> LookUpAsync(JudgmentLookupRun run, CaseBasis basis, JobAttempt attempt, CancellationToken ct)
    {
        var (result, read) = await FoundAsync(run, basis, ct).ConfigureAwait(false);
        return (result, await reanalysis.ReanalyzeAsync(basis, Updated(basis, result, read), attempt, ct).ConfigureAwait(false));
    }

    private async Task<(JudgmentLookup Result, Dictionary<DocumentId, string?> Read)> FoundAsync(JudgmentLookupRun run, CaseBasis basis, CancellationToken ct)
    {
        try
        {
            return await FindAsync(run.LookupId, caseFiles.Read(basis.Files), ct).ConfigureAwait(false);
        }
        catch (PlatformUnavailableException) when (wait.GoesOnAfter(clock.GetUtcNow() - run.RequestedAt))
        {
            throw wait.Awaited(clock.GetUtcNow() - run.RequestedAt, PlatformUnavailableException.Code);
        }
        catch (PlatformUnavailableException) when (CaseFiles.JudgmentLookup.In(basis.Files) is null)
        {
            PlatformTelemetry.PlatformUnavailable.Add(1);
            return (JudgmentLookup.NotAsked(run.LookupId, JudgmentLookupGap.PlatformNotAnswering), []);
        }
    }

    private async Task<(JudgmentLookup Result, Dictionary<DocumentId, string?> Read)> FindAsync(LookupId lookupId, CaseInput input, CancellationToken ct)
    {
        var heldIds = (input.Documents ?? []).Select(p => p.JudgmentId).OfType<JudgmentId>().ToHashSet();
        HashSet<DocumentId> held = [.. heldIds.Select(DocumentKeys.IdOf)];
        var query = input.Subject.IsEntity ? null : JudgmentQuery.Of(input.Subject, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
        if (query is not { Person.NameForms.Count: > 0 })
            return (JudgmentLookup.NotAsked(lookupId, query is null ? JudgmentLookupGap.SubjectKindNotSupported : JudgmentLookupGap.NameNotSent),
                await ReadAsync([], held, ct).ConfigureAwait(false));
        var found = await judgments.FindAsync(query.Person, heldIds, options.MaxJudgments, ct).ConfigureAwait(false);
        var read = await ReadAsync([.. found.Judgments.Select(DocumentKeys.IdOf)], held, ct).ConfigureAwait(false);
        List<LookedUpJudgment> looked = [.. found.Judgments.Select(id => (Id: id, Page: DocumentKeys.IdOf(id)))
            .Select(j => new LookedUpJudgment(j.Id, j.Page, read.TryGetValue(j.Page, out var file) ? file is not null : held.Contains(j.Page)))];
        var notChecked = looked.Exists(j => read.GetValueOrDefault(j.DocumentId) is null) ? found.Incomplete.Append(LookupIncompleteness.DocumentNotRead) : found.Incomplete;
        var lookup = JudgmentLookup.Of(lookupId, query.EveryNameSent ? null : JudgmentLookupGap.NameNotSent, notChecked);
        return (lookup with { Coverage = found.Coverage, LeftOut = found.LeftOut, Judgments = looked }, read);
    }

    private async Task<Dictionary<DocumentId, string?>> ReadAsync(HashSet<DocumentId> found, IEnumerable<DocumentId> held, CancellationToken ct)
    {
        var read = new Dictionary<DocumentId, string?>();
        var settled = documents.GetAllAsync([.. found.Union(held)], TimeSpan.Zero, ct).Where(d => d.Record is null || (d.Record.Status == DocumentStatus.Read && found.Contains(d.DocumentId)));
        await foreach (var (id, document) in settled.ConfigureAwait(false)) read[id] = document is null ? null : DocumentSnapshots.Write(document);
        return read;
    }

    private static Dictionary<string, string> Updated(CaseBasis basis, JudgmentLookup result, Dictionary<DocumentId, string?> read)
    {
        var gone = read.Where(r => r.Value is null).SelectMany(r => new[] { DocumentSnapshots.JudgmentFileName(r.Key), DocumentSnapshots.FileName(r.Key) }).ToHashSet(StringComparer.Ordinal);
        var updated = basis.Files.Where(f => !gone.Contains(f.Key)).ToDictionary(f => f.Key, f => f.Value);
        foreach (var (id, file) in read.Where(r => r.Value is not null)) updated[DocumentSnapshots.JudgmentFileName(id)] = file!;
        if (!basis.HasFiles(updated) || CaseFiles.JudgmentLookup.In(basis.Files)?.StillHoldsAfter(result) != true)
            updated[CaseFiles.JudgmentLookup.FileName] = CaseFiles.JudgmentLookup.Write(result);
        return updated;
    }
}
