using System.Diagnostics;
using Aml.Core.Cases;
using Aml.Core.CaseState;
using Aml.Core.Explanation;
using Aml.Services.Ports;
using Aml.Core.Identity;
using Aml.Core.PublicText;
using Aml.Core.Screening;
using Aml.Core.Screening.Stage;

namespace Aml.Services;

/// <summary>Sole writer of Case state.</summary>
/// <remarks>ponytail: POST /api/cases analyzes inline; high-volume callers use POST /api/batches.</remarks>
public sealed class CaseService(ICaseStore store, TimeProvider clock, TimeZoneInfo timeZone, string appVersion, IListStore? lists = null,
    ProfileExportText? exportText = null, INewsModel? newsModel = null, IEnumerable<IStageReader>? stageReaders = null,
    StageReaderObserver? observeStageReader = null, StageCallObserver? observeStageCall = null, NameFrequencyPolicy? nameFrequency = null,
    FellegiSunterParameters? matchWeight = null, INewsStageReadings? stageReadings = null)
{
    private static DateOnly AnalysisDate(DateTimeOffset now, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);

    private readonly INewsStageReadings readings = stageReadings ?? new InProcessNewsStageReadings(stageReaders ?? [], clock, observeStageReader, observeStageCall);

    private static readonly IReadOnlyDictionary<string, NewsReading> NoReadings = new Dictionary<string, NewsReading>();

    public const int MaxRevisionAttempts = 3;

    /// <summary>Idempotent on (trigger, subject); a Case left at revision 0 by an interrupted attempt gets its first analysis.</summary>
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
        if (created.CurrentRevision > 0) return (created, false);
        return await AnalyzeAsync(created, input, files, beforeWrite, writeIfStageAnswerMissing, ct, yieldToConcurrentFirstRevision: true).ConfigureAwait(false);
    }

    public async Task<CaseRecord?> ReanalyzeAsync(string caseId, CaseInput input, CancellationToken ct,
        IReadOnlyDictionary<string, string>? files = null, Func<Task>? beforeWrite = null, bool writeIfStageAnswerMissing = true)
    {
        var existing = await store.GetAsync(caseId, ct).ConfigureAwait(false);
        return existing is null ? null : (await AnalyzeAsync(existing, input, files, beforeWrite, writeIfStageAnswerMissing, ct).ConfigureAwait(false)).Case;
    }

    /// <summary>Another analysis that took <paramref name="basis"/>'s next revision may hold newer input: nothing is written.</summary>
    public async Task<CaseRecord> ReanalyzeOnAsync(CaseRecord basis, CaseInput input, IReadOnlyDictionary<string, string> files,
        Func<Task> beforeWrite, bool writeIfStageAnswerMissing, CancellationToken ct) =>
        (await AnalyzeAsync(basis, input, files, beforeWrite, writeIfStageAnswerMissing, ct, supersededOnConflict: true).ConfigureAwait(false)).Case;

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
        var hashes = input.Profiles.Keys.Order(StringComparer.Ordinal).Select(id =>
        {
            var content = files?.FirstOrDefault(f => ProfileFiles.IdOf(f.Key) == id).Value;
            return (Id: id, Hash: content is null ? null : ProfileFiles.Hash(content, exportText));
        }).ToList();
        var withFiles = hashes.Where(h => h.Hash is not null).Select(h => h.Id).ToList();
        // One query for the whole Case: the latest list version holding each content, without the texts.
        var listVersions = lists is null || withFiles.Count == 0 ? []
            : (await lists.ContentVersionsAsync(withFiles, ct).ConfigureAwait(false)).ToDictionary(v => (v.ProfileId, v.ContentHash), v => v.Version);
        return hashes.Select(h => h.Hash is not null && listVersions.TryGetValue((h.Id, h.Hash), out var version)
            ? new ProfileUse(h.Id, AnalysisLineage.ListDatabase, version, h.Hash)
            : new ProfileUse(h.Id, AnalysisLineage.CaseFiles, null, h.Hash)).ToList();
    }

    private async Task<(CaseRecord Case, bool Wrote)> AnalyzeAsync(CaseRecord current, CaseInput input, IReadOnlyDictionary<string, string>? files, Func<Task>? beforeWrite,
        bool writeIfStageAnswerMissing, CancellationToken ct, bool yieldToConcurrentFirstRevision = false, bool supersededOnConflict = false)
    {
        using var activity = AmlTelemetry.Source.StartActivity("AnalyzeCase");
        activity?.SetTag("aml.case_id", current.CaseId);
        var started = Stopwatch.GetTimestamp();
        // The bank's local day, not UTC: an account opened today is not after the analysis date at 02:00 in Taipei.
        var asOf = AnalysisDate(clock.GetUtcNow(), timeZone);
        var digestsRead = readings.ReadsDigests;
        var requests = digestsRead ? CaseAnalyzer.NewsReadingRequests(input) : CaseAnalyzer.StageReadingRequests(input);
        // The warm-up, the explanation's repeated questions and a retried write meet one answer (a model's exception included).
        var memo = newsModel is null || digestsRead ? null : new NewsModelMemo(newsModel);
        INewsModel? model = memo;
        Task? warmUp = null;
        using var stopWarmUp = new CancellationTokenSource();
        var explained = false;
        CaseAnalysis analysis;
        IReadOnlyDictionary<string, NewsReading> made = NoReadings;
        try
        {
            if (requests.Count > 0)
            {
                var pending = readings.ReadAsync(requests, asOf, ct);
                warmUp = WarmUp(memo, pending, input, asOf, stopWarmUp);
                made = await pending.ConfigureAwait(false);
            }
            var stages = made.Where(r => r.Value.Stage is not null).ToDictionary(r => r.Key, r => r.Value.Stage!, StringComparer.Ordinal);
            analysis = CaseAnalyzer.Analyze(input, asOf, stages, nameFrequency, matchWeight);
            if (!writeIfStageAnswerMissing && CaseLifecycle.StageAnswerMissing(analysis)) throw new StageAnswerMissingException();
            explained = true;
        }
        finally
        {
            // The warm-up never outlives the analysis. Its exception is not thrown here: the memo keeps it for the real
            // explanation to meet at the same call.
            if (!explained) await stopWarmUp.CancelAsync().ConfigureAwait(false);
            if (warmUp is not null) await warmUp.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        var lineage = AnalysisLineage.Of(input, await ProfileUsesAsync(input, files, ct).ConfigureAwait(false), asOf, appVersion, nameFrequency, matchWeight);
        var read = digestsRead ? made.ToDictionary(r => r.Key, r => r.Value.Digests!, StringComparer.Ordinal) : null;

        for (var attempt = 1; ; attempt++)
        {
            var revision = current.CurrentRevision + 1;
            var status = CaseLifecycle.AfterAnalysis(analysis, current.Status);
            var changes = await ChangesSinceEffectiveRevisionAsync(current, analysis, ct).ConfigureAwait(false);
            var digests = CaseNews.Digests(input, analysis, model, asOf, read);
            var explanation = ExplanationBuilder.Build(input, analysis, changes, digests, asOf, nameFrequency, matchWeight);
            var quality = AnalysisQuality.Of(explanation.Hits, input.Subject.Findings, analysis.NotEvaluatedProfiles.Count);
            var modelVersion = explanation.Hits.Select(h => h.NewsDigest?.Model?.Version).FirstOrDefault(v => v is not null);
            var record = new AnalysisRecord(current.CaseId, revision, CaseLifecycle.Aggregate(analysis),
                analysis, explanation, lineage with { NewsModelVersion = modelVersion }, quality, clock.GetUtcNow());

            // CaseAnalyzer ignores the token: a run that overran its deadline is not written.
            ct.ThrowIfCancellationRequested();
            if (beforeWrite is not null) await beforeWrite().ConfigureAwait(false);
            if (await store.AcceptAnalysisAsync(record, status, files, ct).ConfigureAwait(false))
            {
                CaseTelemetry.AnalysisDuration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                CaseTelemetry.Analyses.Add(1, new KeyValuePair<string, object?>("case_result", record.CaseResult.ToString()));
                activity?.SetTag("aml.revision", revision);
                activity?.SetTag("aml.case_result", record.CaseResult.ToString());
                return (current with
                {
                    CurrentRevision = revision,
                    EffectiveRevision = CaseLifecycle.EffectiveRevision(record.CaseResult, revision, current.EffectiveRevision),
                    Status = status,
                    UpdatedAt = record.CreatedAt,
                }, true);
            }
            if (supersededOnConflict)
                throw new CaseInputSupersededException($"Case {current.CaseId}: revision {revision} was written by another analysis; this re-analysis's input may be older and was not written");
            if (attempt == MaxRevisionAttempts)
                throw new InvalidOperationException($"Case {current.CaseId}: revision {revision} was taken by another analysis {attempt} times");
            current = await store.GetAsync(current.CaseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {current.CaseId} not found");
            if (yieldToConcurrentFirstRevision && current.CurrentRevision > 0) return (current, false);
        }
    }

    // While the readings are awaited, the news models fill the memo. A digest does not depend on the decision, so no analysis runs for it.
    private static Task? WarmUp(NewsModelMemo? memo, Task pending, CaseInput input, DateOnly asOf, CancellationTokenSource stop) =>
        memo is not null && !pending.IsCompleted
            ? Task.Run(() => { _ = CaseNews.Digests(input, CaseAnalyzer.HitProfiles(input), memo.Until(stop.Token), asOf); }, CancellationToken.None)
            : null;

    private async Task<IReadOnlyList<PairChange>?> ChangesSinceEffectiveRevisionAsync(CaseRecord current, CaseAnalysis analysis, CancellationToken ct) =>
        current.EffectiveRevision is { } effective
            ? RevisionChanges.Compare(await SnapshotAsync(current.CaseId, effective, ct).ConfigureAwait(false), RevisionChanges.Snapshot(analysis))
            : null;
}

public sealed class CaseInputSupersededException : Exception
{
    public CaseInputSupersededException() : base("Another analysis took this re-analysis's revision; its input may be older and was not written") { }

    public CaseInputSupersededException(string message) : base(message) { }

    public CaseInputSupersededException(string message, Exception inner) : base(message, inner) { }
}

public sealed class StageAnswerMissingException : Exception
{
    public StageAnswerMissingException() : base("A configured stage model's answer is missing; the analysis was not written") { }

    public StageAnswerMissingException(string message) : base(message) { }

    public StageAnswerMissingException(string message, Exception inner) : base(message, inner) { }
}
