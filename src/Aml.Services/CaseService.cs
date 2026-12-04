using System.Diagnostics;
using Aml.Core.Cases;
using Aml.Core.CaseState;
using Aml.Core.Explanation;
using Aml.Core.NameStatistics;
using Aml.Core.Ports;
using Aml.Core.Identity;
using Aml.Core.PublicText;
using Aml.Core.Screening.Stage;

namespace Aml.Services;

/// <summary>Sole writer of Case state. Awaits the language model's answers, then runs AnalyzeCase synchronously.</summary>
/// <remarks>ponytail: POST /api/cases analyzes inline; high-volume callers use POST /api/batches.</remarks>
/// <param name="observeStageReader">Wraps each stage reader of one analysis (after its budget is taken), so the host can log
/// a missing answer; it must return what the reader returns or rethrow what it throws.</param>
/// <param name="observeStageCall">The same for each awaited call of a reader read ahead (<see cref="BudgetedStageReader.ReadAheadSessionAsync"/>),
/// given the reader's name and the call; that reader is then not wrapped by <paramref name="observeStageReader"/>.</param>
/// <param name="nameFrequency">The countries with name statistics and their configured numbers (NameFrequency:*); the defaults when null.</param>
/// <param name="matchWeight">The match weight's parameter set (Identity:FellegiSunterParameters); the default set when null.</param>
public sealed class CaseService(ICaseStore store, TimeProvider clock, IListStore? lists = null, ProfileExportText? exportText = null,
    INewsModel? newsModel = null, IEnumerable<IStageReader>? stageReaders = null, StageReaderObserver? observeStageReader = null,
    StageCallObserver? observeStageCall = null, NameFrequencyPolicy? nameFrequency = null,
    FellegiSunterParameters? matchWeight = null)
{
    private readonly IStageReader[] stageModels = [.. stageReaders ?? []];

    public const int MaxRevisionAttempts = 3;

    /// <summary>
    /// Idempotent on (trigger, subject): an existing Case is returned unchanged, one left at revision 0 by an interrupted attempt
    /// gets its first analysis, and two concurrent creates store one.
    /// </summary>
    /// <param name="caseId">The id of a new Case; a fresh v7 Guid when null. A batch item passes its job's id, so a re-run of
    /// the job after a lost write stores the same Case.</param>
    /// <param name="writeIfStageAnswerMissing">False: an analysis in which a configured stage model's answer is missing is not
    /// written and throws <see cref="StageAnswerMissingException"/> (a batch job with attempts left retries it).</param>
    public async Task<CaseRecord> CreateAsync(string subjectRef, string triggerEventId, CaseInput input, CancellationToken ct,
        IReadOnlyDictionary<string, string>? files = null, Func<Task>? beforeWrite = null, string? caseId = null, bool writeIfStageAnswerMissing = true) =>
        (await CreateOrGetAsync(subjectRef, triggerEventId, input, ct, files, beforeWrite, caseId, writeIfStageAnswerMissing).ConfigureAwait(false)).Case;

    public async Task<(CaseRecord Case, bool Inserted)> CreateOrGetAsync(string subjectRef, string triggerEventId, CaseInput input, CancellationToken ct,
        IReadOnlyDictionary<string, string>? files = null, Func<Task>? beforeWrite = null, string? caseId = null, bool writeIfStageAnswerMissing = true)
    {
        var now = clock.GetUtcNow();
        var id = caseId ?? Guid.CreateVersion7().ToString();
        var record = new CaseRecord(id, subjectRef, triggerEventId, CaseStatus.Open, 0, null, now, now);
        var created = await store.CreateAsync(record, ct).ConfigureAwait(false);
        var inserted = created == record; // not the id: a replayed batch item finds its Case stored under the id it passed
        if (created.CurrentRevision > 0) return (created, inserted);
        return (await AnalyzeAsync(created, input, files, beforeWrite, writeIfStageAnswerMissing, ct, yieldToConcurrentFirstRevision: true).ConfigureAwait(false), inserted);
    }

    public async Task<CaseRecord?> ReanalyzeAsync(string caseId, CaseInput input, CancellationToken ct,
        IReadOnlyDictionary<string, string>? files = null, Func<Task>? beforeWrite = null, bool writeIfStageAnswerMissing = true)
    {
        var existing = await store.GetAsync(caseId, ct).ConfigureAwait(false);
        return existing is null ? null : await AnalyzeAsync(existing, input, files, beforeWrite, writeIfStageAnswerMissing, ct).ConfigureAwait(false);
    }

    public Task<CaseRecord?> GetAsync(string caseId, CancellationToken ct) => store.GetAsync(caseId, ct);

    public Task<AnalysisRecord?> GetAnalysisAsync(string caseId, int revision, CancellationToken ct) => store.GetAnalysisAsync(caseId, revision, ct);

    public async Task<CaseSummary?> GetSummaryAsync(string caseId, CancellationToken ct) =>
        await GetDetailAsync(caseId, ct).ConfigureAwait(false) is { } d ? CaseViews.Summary(d.Case, d.Effective) : null;

    public async Task<CaseDetail?> GetDetailAsync(string caseId, CancellationToken ct)
    {
        var c = await store.GetAsync(caseId, ct).ConfigureAwait(false);
        if (c is null) return null;
        var effective = c.EffectiveRevision is { } rev ? await store.GetAnalysisAsync(caseId, rev, ct).ConfigureAwait(false) : null;
        return new CaseDetail(c, effective, CaseViews.RevisionsLink(caseId));
    }

    public async Task<(int Revision, HitExplanation Hit)?> GetHitAsync(string caseId, int hitNumber, int? revision, CancellationToken ct)
    {
        var rev = revision ?? (await store.GetAsync(caseId, ct).ConfigureAwait(false))?.EffectiveRevision;
        if (rev is not { } r) return null;
        var hit = (await store.GetAnalysisAsync(caseId, r, ct).ConfigureAwait(false))?.Explanation?.Hits.FirstOrDefault(h => h.HitNumber == hitNumber);
        return hit is null ? null : (r, hit);
    }

    public async Task<IReadOnlyList<RevisionLine>?> GetRevisionsAsync(string caseId, CancellationToken ct) =>
        await store.GetAsync(caseId, ct).ConfigureAwait(false) is null ? null : await store.RevisionsAsync(caseId, ct).ConfigureAwait(false);

    public async Task<CasePage> SearchAsync(string? subjectRef, string? triggerEventId, int pageSize, (DateTimeOffset At, string Id)? after, CancellationToken ct)
    {
        var rows = await store.SearchAsync(subjectRef, triggerEventId, after, pageSize + 1, ct).ConfigureAwait(false);
        var (page, next) = PageToken.Page(rows, pageSize, c => (c.CreatedAt, c.CaseId));
        return new CasePage(page, next);
    }

    private async Task<IReadOnlyList<PairSnapshot>> SnapshotAsync(string caseId, int revision, CancellationToken ct) =>
        await store.GetAnalysisAsync(caseId, revision, ct).ConfigureAwait(false) is { } stored ? RevisionChanges.Snapshot(stored.Result) : [];

    private async Task<IReadOnlyList<ProfileUse>> ProfileUsesAsync(CaseInput input, IReadOnlyDictionary<string, string>? files, CancellationToken ct)
    {
        var uses = new List<ProfileUse>();
        foreach (var id in input.Profiles.Keys.Order(StringComparer.Ordinal))
        {
            var content = files?.FirstOrDefault(f => ProfileFiles.IdOf(f.Key) == id).Value;
            var hash = content is null ? null : ProfileFiles.Hash(content, exportText);
            var listVersionWithSameContent = hash is null || lists is null ? null
                : (await lists.HistoryAsync(id, ct).ConfigureAwait(false)).LastOrDefault(v => v.ContentHash == hash);
            uses.Add(listVersionWithSameContent is null
                ? new ProfileUse(id, AnalysisLineage.CaseFiles, null, hash)
                : new ProfileUse(id, AnalysisLineage.ListDatabase, listVersionWithSameContent.Version, hash));
        }
        return uses;
    }

    private async Task<CaseRecord> AnalyzeAsync(CaseRecord current, CaseInput input, IReadOnlyDictionary<string, string>? files, Func<Task>? beforeWrite,
        bool writeIfStageAnswerMissing, CancellationToken ct, bool yieldToConcurrentFirstRevision = false)
    {
        using var activity = AmlTelemetry.Source.StartActivity("AnalyzeCase");
        activity?.SetTag("aml.case_id", current.CaseId);
        var started = Stopwatch.GetTimestamp();
        // The service's clock, not the machine's: a re-analysis on a given day reads the same, and tests can fix the day.
        var asOf = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        // Without attached news no model is asked.
        var asksModels = input.NewsByProfileId.Values.Any(n => n.Count > 0);
        // While the language model's answers are awaited, reading the recording pass's news on the pool fills the memo
        // for the digests used by the real explanation.
        var model = NewsModelMemo.ForReading(newsModel, stageModels, asksModels);
        Task? warmUp = null;
        using var stopWarmUp = new CancellationTokenSource();
        var explained = false;
        CaseAnalysis analysis;
        try
        {
            var readers = await StageReadAhead.ReadersAsync(stageModels, asksModels, r =>
            {
                var recorded = CaseAnalyzer.Analyze(input, asOf: asOf, stageReaders: r, nameFrequency: nameFrequency, matchWeight: matchWeight);
                if (model is NewsModelMemo memo)
                    warmUp = Task.Run(() => { _ = CaseNews.Digests(input, recorded, memo.Until(stopWarmUp.Token), asOf); }, CancellationToken.None);
            }, clock, observeStageReader, observeStageCall, ct).ConfigureAwait(false);
            analysis = CaseAnalyzer.Analyze(input, asOf: asOf, stageReaders: readers, nameFrequency: nameFrequency, matchWeight: matchWeight);
            if (!writeIfStageAnswerMissing && CaseLifecycle.StageAnswerMissing(analysis)) throw new StageAnswerMissingException();
            explained = true;
        }
        finally
        {
            // The warm-up never outlives the analysis. An analysis that will not be explained (cancelled, failed, to be
            // retried for a missing answer) stops it: it asks the models nothing more, and only the call it is in is waited
            // for. Its exception is not thrown here: the memo keeps a model's, and the real explanation meets it at the
            // same call, as it would without the warm-up.
            if (!explained) await stopWarmUp.CancelAsync().ConfigureAwait(false);
            if (warmUp is not null) await warmUp.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        var execution = CaseLifecycle.Execution(analysis);
        var lineage = AnalysisLineage.Of(input, await ProfileUsesAsync(input, files, ct).ConfigureAwait(false), asOf, nameFrequency, matchWeight);

        for (var attempt = 1; ; attempt++)
        {
            var revision = current.CurrentRevision + 1;
            var status = CaseLifecycle.AfterAnalysis(analysis, current.Status);
            var changes = await ChangesSinceEffectiveRevisionAsync(current, analysis, ct).ConfigureAwait(false);
            var digests = CaseNews.Digests(input, analysis, model, asOf);
            var explanation = ExplanationBuilder.Build(input, analysis, changes, digests, asOf, nameFrequency, matchWeight);
            var quality = AnalysisQuality.Of(explanation.Hits, input.Subject.Findings, analysis.NotEvaluatedProfiles.Count);
            var modelRan = explanation.Hits.Any(h => h.NewsDigest?.Model is not null);
            var record = new AnalysisRecord(current.CaseId, revision, execution, CaseLifecycle.Aggregate(analysis),
                analysis, explanation, lineage with { NewsModelVersion = modelRan ? newsModel!.Version : null }, quality, clock.GetUtcNow());

            // CaseAnalyzer is CPU-bound and ignores the token (the language model's calls before it take it): a run that overran
            // its deadline is not written.
            ct.ThrowIfCancellationRequested();
            if (beforeWrite is not null) await beforeWrite().ConfigureAwait(false);
            if (await store.AcceptAnalysisAsync(record, status, files, ct).ConfigureAwait(false))
            {
                AmlTelemetry.AnalysisDuration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                AmlTelemetry.Analyses.Add(1, new("case_result", record.CaseResult.ToString()), new("execution_status", execution.ToString()));
                activity?.SetTag("aml.revision", revision);
                activity?.SetTag("aml.case_result", record.CaseResult.ToString());
                return current with
                {
                    CurrentRevision = revision,
                    EffectiveRevision = CaseLifecycle.EffectiveRevision(execution, revision, current.EffectiveRevision),
                    Status = status,
                    UpdatedAt = record.CreatedAt,
                };
            }
            if (attempt == MaxRevisionAttempts)
                throw new InvalidOperationException($"Case {current.CaseId}: revision {revision} was taken by another analysis {attempt} times");
            current = await store.GetAsync(current.CaseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {current.CaseId} not found");
            if (yieldToConcurrentFirstRevision && current.CurrentRevision > 0) return current;
        }
    }

    private async Task<IReadOnlyList<PairChange>?> ChangesSinceEffectiveRevisionAsync(CaseRecord current, CaseAnalysis analysis, CancellationToken ct) =>
        current.EffectiveRevision is { } effective
            ? RevisionChanges.Compare(await SnapshotAsync(current.CaseId, effective, ct).ConfigureAwait(false), RevisionChanges.Snapshot(analysis))
            : null;
}

/// <summary>An analysis held back unwritten because a configured stage model's answer is missing (STAGE_READER_NO_ANSWER);
/// the batch job fails with STAGE_NO_ANSWER and retries.</summary>
public sealed class StageAnswerMissingException : Exception
{
    public StageAnswerMissingException() : base("A configured stage model's answer is missing; the analysis was not written") { }

    public StageAnswerMissingException(string message) : base(message) { }

    public StageAnswerMissingException(string message, Exception inner) : base(message, inner) { }
}
