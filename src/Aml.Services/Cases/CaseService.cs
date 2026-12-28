using System.Diagnostics;
using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Host;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.Cases;

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: the store, two times, the lineage and the reading")]
public sealed class CaseService(ICaseStore store, TimeProvider clock, TimeZoneInfo timeZone, ProfileLineage profiles, CaseReading reading)
{
    private static DateOnly AnalysisDate(DateTimeOffset now, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);

    public const int MaxRevisionAttempts = 3;

    public async Task<CaseRecord> CreateAsync(NewCase asked, GatheredInput gathered, RevisionWrite write, CancellationToken ct) =>
        (await CreateOrGetAsync(asked, gathered, write, ct).ConfigureAwait(false)).Case;

    public async Task<(CaseRecord Case, bool Inserted)> CreateOrGetAsync(NewCase asked, GatheredInput gathered, RevisionWrite write, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var id = asked.CaseId ?? new CaseId(Guid.CreateVersion7().ToString());
        var record = new CaseRecord(id, asked.SubjectRef, asked.TriggerEventId, CaseStatus.Open, 0, null, now, now);
        var created = await store.CreateAsync(record, ct).ConfigureAwait(false);
        if (created.CurrentRevision > 0) return (created, false);
        return await AnalyzeAsync(created, gathered, write with { IfTaken = RevisionTaken.YieldToFirstRevision }, ct).ConfigureAwait(false);
    }

    public async Task<CaseRecord?> ReanalyzeAsync(CaseId caseId, GatheredInput gathered, CancellationToken ct)
    {
        var existing = await store.GetAsync(caseId, ct).ConfigureAwait(false);
        return existing is null ? null : (await AnalyzeAsync(existing, gathered, RevisionWrite.Unguarded, ct).ConfigureAwait(false)).Case;
    }

    public async Task<CaseRecord> ReanalyzeOnAsync(CaseRecord basis, GatheredInput gathered, RevisionWrite write, CancellationToken ct) =>
        (await AnalyzeAsync(basis, gathered, write with { IfTaken = RevisionTaken.Superseded }, ct).ConfigureAwait(false)).Case;

    private async Task<IReadOnlyList<PairSnapshot>> SnapshotAsync(CaseId caseId, int revision, CancellationToken ct) =>
        await store.GetAnalysisAsync(caseId, revision, ct).ConfigureAwait(false) is { } stored ? RevisionChanges.Snapshot(stored.Result) : [];

    private async Task<(CaseRecord Case, bool Wrote)> AnalyzeAsync(CaseRecord current, GatheredInput gathered, RevisionWrite write, CancellationToken ct)
    {
        using var activity = AmlTelemetry.Source.StartActivity("AnalyzeCase")?.SetTag("aml.case_id", current.CaseId.ToString());
        var started = Stopwatch.GetTimestamp();
        var asOf = AnalysisDate(clock.GetUtcNow(), timeZone);
        var read = await reading.AnalyzeAsync(gathered.Input, asOf, write.IfStageAnswerMissing, ct).ConfigureAwait(false);
        var lineage = await profiles.OfAsync(gathered, asOf, read.Analysed.Rules, ct).ConfigureAwait(false);

        (CaseRecord Case, bool? Wrote) outcome = (current, null);
        for (var attempt = 1; outcome.Wrote is null; attempt++)
            outcome = await AttemptAsync(outcome.Case, attempt).ConfigureAwait(false);
        return (outcome.Case, outcome.Wrote.Value);

        async Task<(CaseRecord Case, bool? Wrote)> AttemptAsync(CaseRecord basis, int attempt)
        {
            var status = CaseLifecycle.AfterAnalysis(read.Analysed.Analysis, basis.Status);
            var record = await NextRevisionAsync(basis, read, lineage, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (write.BeforeWrite is { } beforeWrite) await beforeWrite().ConfigureAwait(false);
            if (!await store.AcceptAnalysisAsync(record, status, gathered.Files, ct).ConfigureAwait(false)) return await TakenAsync(record, write.IfTaken, attempt, ct).ConfigureAwait(false);
            Observe(record, started, activity);
            return (Written(basis, record, status), true);
        }
    }

    private async Task<(CaseRecord Case, bool? Wrote)> TakenAsync(AnalysisRecord record, RevisionTaken ifTaken, int attempt, CancellationToken ct)
    {
        if (ifTaken == RevisionTaken.Superseded)
            throw new CaseInputSupersededException($"Case {record.CaseId}: revision {record.Revision} was written by another analysis; this re-analysis's input may be older and was not written");
        if (attempt == MaxRevisionAttempts)
            throw new RevisionConflictException($"Case {record.CaseId}: revision {record.Revision} was taken by another analysis {attempt} times");
        var latest = await store.GetAsync(record.CaseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {record.CaseId} not found");
        return (latest, ifTaken == RevisionTaken.YieldToFirstRevision && latest.CurrentRevision > 0 ? false : null);
    }

    private async Task<AnalysisRecord> NextRevisionAsync(CaseRecord basis, ReadCase read, AnalysisLineage lineage, CancellationToken ct)
    {
        var (input, analysis, _, _) = read.Analysed;
        var changes = await ChangesSinceEffectiveRevisionAsync(basis, analysis, ct).ConfigureAwait(false);
        var explanation = ExplanationBuilder.Build(read.Analysed, read.Digests()) with { ChangesFromPreviousRevision = changes };
        var quality = AnalysisQuality.Of(explanation.Hits, input.Subject.Findings, analysis.NotEvaluatedProfiles.Count);
        var modelVersion = explanation.Hits.Select(h => h.NewsDigest?.Model?.Version).FirstOrDefault(v => v is not null);
        return new AnalysisRecord(basis.CaseId, basis.CurrentRevision + 1, CaseLifecycle.Aggregate(analysis),
            analysis, explanation, lineage with { NewsModelVersion = modelVersion }, quality, clock.GetUtcNow());
    }

    private static void Observe(AnalysisRecord record, long started, Activity? activity)
    {
        CaseTelemetry.AnalysisDuration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        CaseTelemetry.Analyses.Add(1, new KeyValuePair<string, object?>("case_result", record.CaseResult.ToString()));
        activity?.SetTag("aml.revision", record.Revision);
        activity?.SetTag("aml.case_result", record.CaseResult.ToString());
    }

    private static CaseRecord Written(CaseRecord basis, AnalysisRecord record, CaseStatus status) => basis with
    {
        CurrentRevision = record.Revision,
        EffectiveRevision = CaseLifecycle.EffectiveRevision(record.CaseResult, record.Revision, basis.EffectiveRevision),
        Status = status,
        UpdatedAt = record.CreatedAt,
    };

    private async Task<IReadOnlyList<PairChange>?> ChangesSinceEffectiveRevisionAsync(CaseRecord current, CaseAnalysis analysis, CancellationToken ct) =>
        current.EffectiveRevision is { } effective
            ? RevisionChanges.Compare(await SnapshotAsync(current.CaseId, effective, ct).ConfigureAwait(false), RevisionChanges.Snapshot(analysis), analysis.NotEvaluatedProfiles)
            : null;
}

internal sealed record ReadCase(AnalysedCase Analysed, INewsModel? Model, IReadOnlyDictionary<string, IReadOnlyList<NewsDigestReading>>? Read)
{
    public IReadOnlyList<IReadOnlyList<NewsDigest>> Digests()
    {
        var news = CaseNews.OfHits(Analysed.Input, Analysed.Analysis.Hits.Select(h => h.Profile));
        return Read is null ? CaseNews.Digests(news, Model, Analysed.AsOf) : CaseNews.Digests(news, Read);
    }
}

public sealed class CaseReading(INewsStageReadings readings, IdentityRules rules, INewsModel? newsModel = null)
{
    private static readonly IReadOnlyDictionary<string, NewsReading> NoReadings = new Dictionary<string, NewsReading>();

    internal async Task<ReadCase> AnalyzeAsync(CaseInput input, DateOnly asOf, bool ifStageAnswerMissing, CancellationToken ct)
    {
        var digestsRead = readings.ReadsDigests;
        var requests = digestsRead ? CaseAnalyzer.NewsReadingRequests(input) : CaseAnalyzer.StageReadingRequests(input);
        var memo = newsModel is null || digestsRead ? null : new NewsModelMemo(newsModel);
        using var warmUp = new WarmUp(memo, input, asOf);
        var explained = false;
        try
        {
            var pending = requests.Count > 0 ? readings.ReadAsync(requests, asOf, ct) : Task.FromResult(NoReadings);
            warmUp.StartBeside(pending);
            var made = await pending.ConfigureAwait(false);
            var analysed = Analyze(input, asOf, made);
            RequireStageAnswers(analysed.Analysis, ifStageAnswerMissing);
            explained = true;
            return new(analysed, memo, digestsRead ? made.ToDictionary(r => r.Key, r => r.Value.Digests!, StringComparer.Ordinal) : null);
        }
        finally
        {
            await warmUp.EndAsync(explained).ConfigureAwait(false);
        }
    }

    private AnalysedCase Analyze(CaseInput input, DateOnly asOf, IReadOnlyDictionary<string, NewsReading> made)
    {
        var stages = made.Where(r => r.Value.Stage is not null).ToDictionary(r => r.Key, r => r.Value.Stage!, StringComparer.Ordinal);
        return new(input, CaseAnalyzer.Analyze(input, asOf, stages, rules), asOf, rules);
    }

    private static void RequireStageAnswers(CaseAnalysis analysis, bool ifStageAnswerMissing)
    {
        if (!ifStageAnswerMissing && CaseLifecycle.StageAnswerMissing(analysis)) throw new StageAnswerMissingException();
    }

    private sealed class WarmUp(NewsModelMemo? memo, CaseInput input, DateOnly asOf) : IDisposable
    {
        private readonly CancellationTokenSource stop = new();
        private Task? running;

        public void StartBeside(Task pending) =>
            running = memo is not null && !pending.IsCompleted
                ? Task.Run(() => { _ = CaseNews.Digests(CaseNews.OfHits(input, CaseAnalyzer.HitProfiles(input)), memo.Until(stop.Token), asOf); }, CancellationToken.None)
                : null;

        public async Task EndAsync(bool explained)
        {
            if (!explained) await stop.CancelAsync().ConfigureAwait(false);
            if (running is not null) await running.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        public void Dispose() => stop.Dispose();
    }
}

public sealed class CaseInputSupersededException : Exception
{
    public CaseInputSupersededException(string message) : base(message) { }
}

public sealed class RevisionConflictException : Exception
{
    public RevisionConflictException(string message) : base(message) { }
}
