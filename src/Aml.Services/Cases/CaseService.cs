using System.Diagnostics;
using Aml.Contracts.Cases;
using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Services.Host;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.Cases;

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: the store, two times, the lineage, the reading and the workflow")]
public sealed class CaseService(ICaseStore store, TimeProvider clock, TimeZoneInfo timeZone, ProfileLineage profiles, CaseReading reading, CaseWorkflow workflow)
{
    public async Task<CaseRecord> AnalyzeAsync(CaseRecord basis, GatheredInput gathered, RevisionWrite write, CancellationToken ct)
    {
        using var activity = AmlTelemetry.Source.StartActivity("AnalyzeCase")?.SetTag("aml.case_id", basis.CaseId.ToString());
        var started = Stopwatch.GetTimestamp();
        var pinned = await PinnedReadingsAsync(basis, ct).ConfigureAwait(false);
        var (analysed, digests, files) = await reading.ReadAsync(gathered, new(clock.Today(timeZone), write, pinned), ct).ConfigureAwait(false);
        var explanation = ExplanationBuilder.Build(analysed, digests);
        var lineage = await profiles.OfAsync(gathered, analysed, ct).ConfigureAwait(false);
        explanation = explanation with { ChangesFromPreviousRevision = await ChangesSinceEffectiveRevisionAsync(basis, analysed.Analysis, ct).ConfigureAwait(false) };
        var record = new AnalysisRecord(basis.CaseId, basis.NextRevision(), analysed.Analysis, explanation,
            lineage with { NewsModelVersion = NewsModelVersion(explanation) }, QualityOf(analysed, explanation), clock.GetUtcNow());
        var accepted = await WriteAsync(basis, record, new(files, CaseWorkflowJob.After(record, workflow), write.Ends), write.BeforeWrite, ct).ConfigureAwait(false);
        Observe(record, started, activity);
        return accepted;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "One write: the Case before it, the revision, its input and next job, and what comes just before")]
    private async Task<CaseRecord> WriteAsync(CaseRecord basis, AnalysisRecord record, RevisionInput input, Func<Task>? before, CancellationToken ct)
    {
        var accepted = basis.Accept(record);
        ct.ThrowIfCancellationRequested();
        await (before?.Invoke() ?? Task.CompletedTask).ConfigureAwait(false);
        return await store.AcceptAnalysisAsync(accepted, record, input, ct).ConfigureAwait(false) ? accepted
            : throw new CaseInputSupersededException($"Case {record.CaseId}: revision {record.Revision} was written by another analysis; this one's input may be older and was not written");
    }

    private static string? NewsModelVersion(CaseExplanation explanation) =>
        explanation.Alerts.SelectMany(alert => alert.NewsDigests).Select(digest => digest.Model?.Version).FirstOrDefault(v => v is not null);

    private static AnalysisQuality QualityOf(AnalysedCase analysed, CaseExplanation explanation) =>
        AnalysisQuality.Of(explanation.Alerts, analysed.Input.Subject.Findings, analysed.Analysis.NotEvaluatedProfiles.Count);

    private static void Observe(AnalysisRecord record, long started, Activity? activity)
    {
        CaseTelemetry.AnalysisDuration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        CaseTelemetry.Analyses.Add(1, new KeyValuePair<string, object?>("case_result", record.CaseResult.ToString()));
        activity?.SetTag("aml.revision", record.Revision);
        activity?.SetTag("aml.case_result", record.CaseResult.ToString());
    }

    private async Task<IReadOnlyDictionary<string, NewsReading>?> PinnedReadingsAsync(CaseRecord basis, CancellationToken ct)
    {
        if (basis.CurrentRevision == 0) return null;
        return await store.LatestInputAsync(basis.CaseId, ct).ConfigureAwait(false) is { } held ? CaseFiles.NewsReadings.In(held) : null;
    }

    private async Task<IReadOnlyList<PairChange>?> ChangesSinceEffectiveRevisionAsync(CaseRecord basis, CaseAnalysis analysis, CancellationToken ct)
    {
        if (basis.EffectiveRevision is not { } effective) return null;
        var stored = await store.GetAnalysisAsync(basis.CaseId, effective, ct).ConfigureAwait(false);
        return RevisionChanges.Compare(stored?.Result, analysis);
    }
}

internal static class BankDay
{
    public static DateOnly Today(this TimeProvider clock, TimeZoneInfo bank) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), bank).DateTime);
}

public sealed record RevisionWrite(Func<Task>? BeforeWrite, bool IfStageAnswerMissing)
{
    public UnreadNews? IfNewsNotRead { get; init; }

    public bool AsksGivenUpNewsAgain { get; init; }

    public JobLease? Ends { get; init; }

    public static RevisionWrite Of(JobAttempt attempt) =>
        new(attempt.BeforeWrite, IfStageAnswerMissing: attempt.LastAttempt) { IfNewsNotRead = attempt.LastAttempt ? UnreadNews.Pending : null };
}

internal sealed record ReadingContext(DateOnly AsOf, RevisionWrite Write, IReadOnlyDictionary<string, NewsReading>? Pinned)
{
    public NewsReading? Held(string contentKey) =>
        Pinned?.GetValueOrDefault(contentKey) is { } held && (held.IsWhole() || held.IsGivenUp() && !Write.AsksGivenUpNewsAgain) ? held : null;
}

public sealed class CaseReading(INewsStageReadings readings, IdentityRules rules)
{
    internal async Task<(AnalysedCase Analysed, IReadOnlyList<IReadOnlyList<NewsDigest>> Digests, IReadOnlyDictionary<string, string> Files)> ReadAsync(GatheredInput gathered, ReadingContext context, CancellationToken ct)
    {
        var (input, asOf, requests) = (gathered.Input, context.AsOf, CaseAnalyzer.NewsReadingRequests(gathered.Input));
        var keys = requests.ToDictionary(r => r.ReadingKey, r => KeptReadings.ContentKey(r, asOf), StringComparer.Ordinal);
        var made = await ReadAllAsync(requests, keys, context, ct).ConfigureAwait(false);
        var stages = made.Where(r => r.Value.Stage is not null).ToDictionary(r => r.Key, r => r.Value.Stage!, StringComparer.Ordinal);
        var analysis = CaseAnalyzer.Analyze(input, asOf, stages, rules);
        if (!context.Write.IfStageAnswerMissing && analysis.StageAnswerMissing()) throw new StageAnswerMissingException();
        var files = WithReadings(gathered.Files, keys, made);
        return (new(input with { SourceHashes = WithReadingsHash(input.SourceHashes, files) }, analysis, asOf, rules, readings.NewsModel), CaseNews.Digests(input, made), files);
    }

    private static Dictionary<string, string>? WithReadingsHash(IReadOnlyDictionary<string, string>? hashes, Dictionary<string, string> files)
    {
        if (hashes is null) return null;
        var named = new Dictionary<string, string>(hashes.Where(h => !CaseFiles.NewsReadings.IsFile(h.Key)), StringComparer.Ordinal);
        if (files.GetValueOrDefault(CaseFiles.NewsReadings.FileName) is { } kept) named[CaseFiles.NewsReadings.FileName] = DocumentRecord.TextHash(kept);
        return named;
    }

    private async Task<IReadOnlyDictionary<string, NewsReading>> ReadAllAsync(IReadOnlyList<NewsStageRequest> requests, Dictionary<string, string> keys, ReadingContext context, CancellationToken ct)
    {
        var reused = requests.Select(r => (r.ReadingKey, Held: context.Held(keys[r.ReadingKey]))).Where(r => r.Held is not null)
            .ToDictionary(r => r.ReadingKey, r => r.Held!, StringComparer.Ordinal);
        var missing = requests.Where(r => !reused.ContainsKey(r.ReadingKey)).ToList();
        var made = await MadeAsync(missing, context.AsOf, context.Write.IfNewsNotRead, ct).ConfigureAwait(false);
        return reused.Concat(made).ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal);
    }

    private static Dictionary<string, string> WithReadings(IReadOnlyDictionary<string, string> files, Dictionary<string, string> keys, IReadOnlyDictionary<string, NewsReading> made)
    {
        var settled = made.Where(r => r.Value.IsWhole() || r.Value.IsGivenUp()).GroupBy(r => keys[r.Key], StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);
        var updated = new Dictionary<string, string>(files.Where(f => !CaseFiles.NewsReadings.IsFile(f.Key)), StringComparer.Ordinal);
        if (settled.Count > 0) updated[CaseFiles.NewsReadings.FileName] = CaseFiles.NewsReadings.Write(settled);
        return updated;
    }

    private async Task<IReadOnlyDictionary<string, NewsReading>> MadeAsync(List<NewsStageRequest> requests, DateOnly asOf, UnreadNews? ifNotRead, CancellationToken ct)
    {
        var made = new Dictionary<string, NewsReading>(StringComparer.Ordinal);
        if (requests.Count == 0) return made;
        try
        {
            await foreach (var (key, reading) in readings.ReadAsync(requests, asOf, ct).ConfigureAwait(false)) made[key] = reading;
            return made;
        }
        catch (PlatformUnavailableException) when (ifNotRead is not null)
        {
            PlatformTelemetry.PlatformUnavailable.Add(1);
            return requests.ToDictionary(r => r.ReadingKey, r => made.GetValueOrDefault(r.ReadingKey) ?? NewsReading.NotRead(r, ifNotRead.Value), StringComparer.Ordinal);
        }
    }
}

public sealed class CaseInputSupersededException : Exception
{
    public CaseInputSupersededException(string message) : base(message) { }
}
