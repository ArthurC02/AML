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
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.Cases;

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: the store, two times, the lineage and the reading")]
public sealed class CaseService(ICaseStore store, TimeProvider clock, TimeZoneInfo timeZone, ProfileLineage profiles, CaseReading reading)
{
    public const int MaxRevisionAttempts = 3;

    public async Task<(CaseRecord Case, bool Inserted)> CreateOrGetAsync(NewCase asked, GatheredInput gathered, JobAttempt? attempt, CancellationToken ct)
    {
        var created = await store.CreateAsync(CaseRecord.Opened(asked, clock.GetUtcNow()), ct).ConfigureAwait(false);
        if (created.HasRevision()) return (created, false);
        return await AnalyzeAsync(created, gathered, RevisionWrite.Of(attempt, RevisionTaken.YieldToFirstRevision), ct).ConfigureAwait(false);
    }

    public async Task<CaseRecord?> ReanalyzeAsync(CaseId caseId, GatheredInput gathered, CancellationToken ct)
    {
        var existing = await store.GetAsync(caseId, ct).ConfigureAwait(false);
        return existing is null ? null : (await AnalyzeAsync(existing, gathered, RevisionWrite.Of(null, RevisionTaken.Retry), ct).ConfigureAwait(false)).Case;
    }

    public async Task<(CaseRecord Case, bool Wrote)> AnalyzeAsync(CaseRecord basis, GatheredInput gathered, RevisionWrite write, CancellationToken ct)
    {
        using var activity = AmlTelemetry.Source.StartActivity("AnalyzeCase")?.SetTag("aml.case_id", basis.CaseId.ToString());
        var started = Stopwatch.GetTimestamp();
        var asOf = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), timeZone).DateTime);
        var (analysed, digests) = await reading.ReadAsync(gathered.Input, asOf, write.IfStageAnswerMissing, ct).ConfigureAwait(false);
        var explanation = ExplanationBuilder.Build(analysed, digests);
        var lineage = await profiles.OfAsync(gathered, asOf, analysed.Rules, ct).ConfigureAwait(false);
        var record = new AnalysisRecord(basis.CaseId, basis.NextRevision(), analysed.Analysis, explanation,
            lineage with { NewsModelVersion = NewsModelVersion(explanation) }, QualityOf(analysed, explanation), clock.GetUtcNow());
        var wrote = false;
        for (var attempt = 1; !wrote && !write.YieldsTo(basis); attempt++)
        {
            record = await AsNextRevisionAsync(record, basis, ct).ConfigureAwait(false);
            var accepted = basis.Accept(record);
            ct.ThrowIfCancellationRequested();
            await (write.BeforeWrite?.Invoke() ?? Task.CompletedTask).ConfigureAwait(false);
            wrote = await store.AcceptAnalysisAsync(accepted, record, gathered.Files, ct).ConfigureAwait(false);
            basis = wrote ? accepted : await LatestAsync(record, write.IfTaken, attempt, ct).ConfigureAwait(false);
        }
        if (wrote) Observe(record, started, activity);
        return (basis, wrote);
    }

    private async Task<CaseRecord> LatestAsync(AnalysisRecord record, RevisionTaken ifTaken, int attempt, CancellationToken ct)
    {
        if (ifTaken == RevisionTaken.Superseded)
            throw new CaseInputSupersededException($"Case {record.CaseId}: revision {record.Revision} was written by another analysis; this re-analysis's input may be older and was not written");
        if (attempt == MaxRevisionAttempts)
            throw new RevisionConflictException($"Case {record.CaseId}: revision {record.Revision} was taken by another analysis {attempt} times");
        return await store.GetAsync(record.CaseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {record.CaseId} not found");
    }

    private static string? NewsModelVersion(CaseExplanation explanation) =>
        explanation.Alerts.SelectMany(alert => alert.NewsDigests).Select(digest => digest.Model?.Version).FirstOrDefault(v => v is not null);

    private static AnalysisQuality QualityOf(AnalysedCase analysed, CaseExplanation explanation) =>
        AnalysisQuality.Of(explanation.Alerts, analysed.Input.Subject.Findings, analysed.Analysis.NotEvaluatedProfiles.Count);

    private async Task<AnalysisRecord> AsNextRevisionAsync(AnalysisRecord explained, CaseRecord basis, CancellationToken ct)
    {
        var changes = await ChangesSinceEffectiveRevisionAsync(basis, explained.Result, ct).ConfigureAwait(false);
        return explained with { Revision = basis.NextRevision(), Explanation = explained.Explanation with { ChangesFromPreviousRevision = changes }, CreatedAt = clock.GetUtcNow() };
    }

    private static void Observe(AnalysisRecord record, long started, Activity? activity)
    {
        CaseTelemetry.AnalysisDuration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        CaseTelemetry.Analyses.Add(1, new KeyValuePair<string, object?>("case_result", record.CaseResult.ToString()));
        activity?.SetTag("aml.revision", record.Revision);
        activity?.SetTag("aml.case_result", record.CaseResult.ToString());
    }

    private async Task<IReadOnlyList<PairChange>?> ChangesSinceEffectiveRevisionAsync(CaseRecord basis, CaseAnalysis analysis, CancellationToken ct)
    {
        if (basis.EffectiveRevision is not { } effective) return null;
        var stored = await store.GetAnalysisAsync(basis.CaseId, effective, ct).ConfigureAwait(false);
        return RevisionChanges.Compare(stored is null ? [] : RevisionChanges.Snapshot(stored.Result), RevisionChanges.Snapshot(analysis), analysis.NotEvaluatedProfiles);
    }
}

public sealed class CaseReading(INewsStageReadings readings, IdentityRules rules, INewsModel? newsModel = null)
{
    private static readonly IReadOnlyDictionary<string, NewsReading> NoReadings = new Dictionary<string, NewsReading>();

    internal async Task<(AnalysedCase Analysed, IReadOnlyList<IReadOnlyList<NewsDigest>> Digests)> ReadAsync(CaseInput input, DateOnly asOf, bool ifStageAnswerMissing, CancellationToken ct)
    {
        if (!readings.ReadsDigests)
            return await DigestsBeside.ReadAsync(async () => Analysed(await MadeAsync(CaseAnalyzer.StageReadingRequests(input), asOf, ct).ConfigureAwait(false)),
                stop => CaseNews.Digests(input, CaseAnalyzer.AlertProfiles(input), CaseNews.ReadBy(newsModel is null ? null : new NewsModelMemo(newsModel, stop), asOf)), ct).ConfigureAwait(false);
        var made = await MadeAsync(CaseAnalyzer.NewsReadingRequests(input), asOf, ct).ConfigureAwait(false);
        return (Analysed(made), CaseNews.Digests(input, CaseAnalyzer.AlertProfiles(input), (profile, _, i) => made[CaseNews.ReadingKey(profile)].Digests![i]));

        AnalysedCase Analysed(IReadOnlyDictionary<string, NewsReading> read)
        {
            var stages = read.Where(r => r.Value.Stage is not null).ToDictionary(r => r.Key, r => r.Value.Stage!, StringComparer.Ordinal);
            var analysis = CaseAnalyzer.Analyze(input, asOf, stages, rules);
            return ifStageAnswerMissing || !analysis.StageAnswerMissing() ? new(input, analysis, asOf, rules) : throw new StageAnswerMissingException();
        }
    }

    private Task<IReadOnlyDictionary<string, NewsReading>> MadeAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct) =>
        requests.Count > 0 ? readings.ReadAsync(requests, asOf, ct) : Task.FromResult(NoReadings);
}

public sealed class CaseInputSupersededException : Exception
{
    public CaseInputSupersededException(string message) : base(message) { }
}

public sealed class RevisionConflictException : Exception
{
    public RevisionConflictException(string message) : base(message) { }
}
