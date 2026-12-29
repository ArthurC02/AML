using System.Diagnostics;
using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.SharedKernel;
using Aml.Services.Host;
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
        var asOf = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), timeZone).DateTime);
        var (analysed, digests) = await reading.ReadAsync(gathered.Input, asOf, write, ct).ConfigureAwait(false);
        var explanation = ExplanationBuilder.Build(analysed, digests);
        var lineage = await profiles.OfAsync(gathered, analysed, ct).ConfigureAwait(false);
        explanation = explanation with { ChangesFromPreviousRevision = await ChangesSinceEffectiveRevisionAsync(basis, analysed.Analysis, ct).ConfigureAwait(false) };
        var record = new AnalysisRecord(basis.CaseId, basis.NextRevision(), analysed.Analysis, explanation,
            lineage with { NewsModelVersion = NewsModelVersion(explanation) }, QualityOf(analysed, explanation), clock.GetUtcNow());
        var accepted = await WriteAsync(basis, record, new(gathered.Files, CaseWorkflowJob.After(record, workflow), write.Ends), write.BeforeWrite, ct).ConfigureAwait(false);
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

    private async Task<IReadOnlyList<PairChange>?> ChangesSinceEffectiveRevisionAsync(CaseRecord basis, CaseAnalysis analysis, CancellationToken ct)
    {
        if (basis.EffectiveRevision is not { } effective) return null;
        var stored = await store.GetAnalysisAsync(basis.CaseId, effective, ct).ConfigureAwait(false);
        return RevisionChanges.Compare(stored?.Result, analysis);
    }
}

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: the readings, the rules and the two optional readers of the news")]
public sealed class CaseReading(INewsStageReadings readings, IdentityRules rules, INewsModel? newsModel = null, ArticleFactReadings? facts = null)
{
    internal async Task<(AnalysedCase Analysed, IReadOnlyList<IReadOnlyList<NewsDigest>> Digests)> ReadAsync(CaseInput input, DateOnly asOf, RevisionWrite write, CancellationToken ct)
    {
        if (!readings.ReadsDigests)
        {
            var started = facts?.Started() ?? 0;
            var (analysed, digests) = await DigestedBesideAsync(async () => Analysed(await MadeAsync(CaseAnalyzer.StageReadingRequests(input), asOf, ifNotRead: null, ct).ConfigureAwait(false)),
                stop => CaseNews.Digests(input, CaseAnalyzer.AlertProfiles(input), CaseNews.ReadBy(newsModel is null ? null : new NewsModelMemo(newsModel, [], stop), asOf)), ct).ConfigureAwait(false);
            return (analysed, facts is null ? digests : CaseNews.WithFacts(digests, await facts.ReadAsync(analysed.Articles(digests), started, ct).ConfigureAwait(false)));
        }
        var made = await MadeAsync(CaseAnalyzer.NewsReadingRequests(input), asOf, write.IfNewsNotRead, ct).ConfigureAwait(false);
        return (Analysed(made), CaseNews.Digests(input, CaseAnalyzer.AlertProfiles(input), CaseNews.ReadIn(made)));

        AnalysedCase Analysed(IReadOnlyDictionary<string, NewsReading> read)
        {
            var stages = read.Where(r => r.Value.Stage is not null).ToDictionary(r => r.Key, r => r.Value.Stage!, StringComparer.Ordinal);
            var analysis = CaseAnalyzer.Analyze(input, asOf, stages, rules);
            return write.IfStageAnswerMissing || !analysis.StageAnswerMissing()
                ? new(input, analysis, asOf, rules, new(KnownHere: !readings.ReadsDigests, newsModel?.Version)) : throw new StageAnswerMissingException();
        }
    }

    private static async Task<(AnalysedCase Analysed, IReadOnlyList<IReadOnlyList<NewsDigest>> Digests)> DigestedBesideAsync(Func<Task<AnalysedCase>> analyse,
        Func<CancellationToken, IReadOnlyList<IReadOnlyList<NewsDigest>>> digest, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var analysing = analyse();
        var digesting = Task.Run(() => digest(stop.Token), CancellationToken.None);
        try
        {
            return (await analysing.ConfigureAwait(false), await digesting.ConfigureAwait(false));
        }
        catch
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await ((Task)digesting).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw;
        }
    }

    private async Task<IReadOnlyDictionary<string, NewsReading>> MadeAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, UnreadNews? ifNotRead, CancellationToken ct)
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
