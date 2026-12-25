using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.Cases.Persistence;
using Aml.Infra.Cases.Txt;
using Aml.Infra.Persistence;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests;

/// <summary>Answers every lookup with what is set, and keeps each query.</summary>
internal sealed class FakeJudgmentLookup : IJudgmentLookup
{
    public static readonly LookupCoverage Covered = new(new DateTimeOffset(2026, 12, 4, 1, 27, 0, TimeSpan.Zero), LookupPages.Collected);

    public JudgmentsFound Found { get; set; } = new([], 0, [], Covered);

    public Exception? Failure { get; set; }

    public ConcurrentQueue<(string Names, int? BirthYear)> Asked { get; } = new();

    public int? Most { get; private set; }

    public Task<JudgmentsFound> FindAsync(IReadOnlyList<string> nameForms, int? birthYear, IReadOnlySet<JudgmentId> held, int most, CancellationToken ct)
    {
        Most = most;
        Asked.Enqueue((string.Join('|', nameForms), birthYear));
        return Failure is { } e ? Task.FromException<JudgmentsFound>(e) : Task.FromResult(Found);
    }
}

/// <summary>A platform that answers a page of the judgments it holds at a time, asked by the bank's own client.</summary>
internal sealed class PagedJudgments(int pageSize)
{
    public IReadOnlyList<PageRecord> Held { get; set; } = [];

    public int Asked { get; private set; }

    public IJudgmentLookup Client(TimeProvider clock) => new PlatformJudgmentLookup(PlatformStub.Client(new(AnswerAsync)), TimeSpan.FromSeconds(120), clock);

    private async Task<HttpResponseMessage> AnswerAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Asked++;
        var from = int.Parse((string?)JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!["pageToken"] ?? "0", CultureInfo.InvariantCulture);
        var next = from + pageSize < Held.Count ? (from + pageSize).ToString(CultureInfo.InvariantCulture) : null;
        var answer = new LookupPersonsResponse(1, next is null, next is null ? [] : [LookupIncompleteness.MorePages], FakeJudgmentLookup.Covered,
            [.. Held.Skip(from).Take(pageSize).Select(j => new LookedUpPerson(j with { Text = null, Persons = null, OtherEvents = null }, j.Persons![0]))], 0, next);
        return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(answer, AmlJson.Options), System.Text.Encoding.UTF8, "application/json") };
    }
}

/// <summary>A Case's judgment lookup on SQLite, its platform from memory; a job is run as a claim holds it, without a worker.</summary>
internal sealed class LookupJobs
{
    public const string Name = "張文華";

    private readonly SqliteDatabase _db;

    public LookupJobs(SqliteDatabase db, ICaseStore cases, CaseService analyses, TimeProvider clock, Func<IJudgmentLookupStore, IJudgmentLookupStore>? store = null,
        IJudgmentLookup? platform = null)
    {
        _db = db;
        Store = new JudgmentLookupStore(db);
        Job = new CaseLookupJob(store?.Invoke(Store) ?? Store, Documents, cases, analyses, new FakeCaseInputFiles(TxtCaseReader.ReadFiles), new(), clock, platform ?? Platform);
    }

    /// <summary>A collected judgment, its persons keyed by its own id.</summary>
    public static PageRecord Judgment(string id, string text)
    {
        var court = JudgmentId.Parse(id);
        var page = LookupPages.Judgment(text) with { PageId = DocumentKeys.PageOf(court), JudgmentId = court, ContentHash = PageSnapshots.TextHash(text) };
        return page with { Persons = [.. page.Persons!.Select((p, i) => p with { ProfileKey = ProfileKey.PagePerson(page.PageId, i + 1, court) })] };
    }

    /// <summary>As many judgments naming the subject, in the order of their documents' ids.</summary>
    public static IReadOnlyList<PageRecord> Judgments(int count) =>
        [.. Enumerable.Range(1, count).Select(n => Judgment($"TPDM,115,金訴,{n},20260615,1", $"被告{Name}涉嫌詐欺，遭起訴。")).OrderBy(j => j.PageId.ToString(), StringComparer.Ordinal)];

    public JudgmentLookupStore Store { get; }

    public ScriptedPages Documents { get; } = new();

    public FakeJudgmentLookup Platform { get; } = new();

    public CaseLookupJob Job { get; }

    /// <summary>The platform finds these judgments, each held read.</summary>
    public void Finds(params PageRecord[] judgments)
    {
        foreach (var j in judgments) Documents.Pages[j.PageId] = j;
        Platform.Found = Platform.Found with { Judgments = [.. judgments.Select(j => j.JudgmentId!)] };
    }

    public async Task<JudgmentLookupRun> SubmitAsync(CaseId caseId, CancellationToken ct) => (await Job.SubmitAsync(caseId, ct))!;

    public async Task<JobOutcome> RunAsync(JudgmentLookupRun run, CancellationToken ct)
    {
        await HoldAsync(run, "test-worker", ct);
        return await Job.RunAsync(Attempt(run), ct);
    }

    public async Task<JudgmentLookupRun> LookUpAsync(CaseId caseId, CancellationToken ct)
    {
        var run = await SubmitAsync(caseId, ct);
        await RunAsync(run, ct);
        return (await Store.GetAsync(run.LookupId, ct))!;
    }

    public async Task HoldAsync(JudgmentLookupRun run, string owner, CancellationToken ct)
    {
        await using var c = await _db.OpenAsync(ct);
        await c.ExecuteAsync("UPDATE job SET status = 'RUNNING', lease_owner = @owner WHERE job_id = @jobId", new { owner, jobId = run.JobId.ToString() });
    }

    public static JobAttempt Attempt(JudgmentLookupRun run) =>
        new(run.JobId, JsonSerializer.Serialize(new LookupJob(run.LookupId), AmlJson.Options), true, default, () => Task.CompletedTask, "test-worker");
}
