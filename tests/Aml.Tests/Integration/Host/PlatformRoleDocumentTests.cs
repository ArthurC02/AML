extern alias platform;

using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.Search;
using Aml.Core.SharedKernel.TextCleaning;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using platform::Aml.Platform.Roles;

namespace Aml.Tests.Integration.Host;

[Integration(typeof(PlatformRole), typeof(SearchClients))]
public sealed class PlatformRoleDocumentTests : PlatformRoleTestBase
{
    private static readonly byte[] Article = Encoding.UTF8.GetBytes("<html><body><article><h1>詐欺案起訴</h1><p>被告張文華涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>");

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task A_document_by_url_or_by_search_is_read_by_acquisition_and_answered_by_evidence_api(bool searched, int facts)
    {
        await using var search = CloudRoles.Host("search", _cloud, _clock, services: s => s.AddSingleton<IWebSearch>(new RoleWebSearch(Url)));
        using var arrivals = new Arrivals(search.Server.CreateHandler());
        await using var acquisition = CloudRoles.Host("acquisition", _cloud, _clock, web: CloudRoles.Web(() => (HttpStatusCode.OK, "text/html", Article)));
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, arrivals);
        using var bank = evidence.CreateClient();
        using var queue = acquisition.CreateClient();

        await SubmittedIsPendingAsync(bank, searched);

        using var delivered = await queue.SendAsync(CloudRoles.Delivery(Assert.Single(_cloud.Tasks).Value, 0), Ct);

        Assert.Equal(HttpStatusCode.OK, delivered.StatusCode);
        using var read = await bank.GetAsync($"/v1/documents/{Id}", Ct);
        var document = (await BodyAsync(read))["document"]!;
        Assert.Equal(("READ", "張文華"), ((string?)document["status"], (string?)document["persons"]![0]!["name"]));
        Assert.Equal(facts, _cloud.Facts.Count);
        Assert.All(_cloud.Facts, f => Assert.Equal($"WEB:{Id}", f["document_key"]));
        Assert.DoesNotContain(_cloud.Names, n => n.StartsWith("pending/", StringComparison.Ordinal));
        Assert.Equal([$"POST {CloudRoles.SearchUrl}/internal/{(searched ? "searches" : "documents")}"], arrivals.Seen.Select(s => string.Join(' ', s.Split(' ')[..2])));

        using var schedule = search.CreateClient();
        await OnlyASearchedDocumentIsSweptAsync(schedule, bank, searched);
    }

    [Fact]
    public async Task The_event_scores_of_a_document_s_reading_are_kept_with_it_and_answer_its_digest()
    {
        FakeNewsModel Model(float indicted) => new(new Dictionary<string, string> { ["張文華"] = "PER-Suspect" }, ("張文華", "提起公訴", "Indictment", indicted));
        var (reading, digesting) = (Model(.9f), Model(.6f));
        await using var search = CloudRoles.Host("search", _cloud, _clock);
        await using var acquisition = CloudRoles.Host("acquisition", _cloud, _clock, web: CloudRoles.Web(() => (HttpStatusCode.OK, "text/html", Article)), services: s => s.AddSingleton<INewsModel>(reading));
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search.Server.CreateHandler(), services: s => s.AddSingleton<INewsModel>(digesting));
        using var bank = evidence.CreateClient();
        using var queue = acquisition.CreateClient();
        await SubmittedIsPendingAsync(bank, searched: false);
        (await queue.SendAsync(CloudRoles.Delivery(Assert.Single(_cloud.Tasks).Value, 0), Ct)).Dispose();

        using var held = await bank.PostAsync("/v1/documents/lookup", CloudRoles.Json($$"""{"documentIds":["{{Id}}"],"includeText":true}"""), Ct);
        var page = await held.Content.ReadAsStringAsync(Ct);
        var hash = DocumentRecord.TextHash(TextFolding.ForReading((string)JsonNode.Parse(page.Split('\n')[0])!["document"]!["text"]!));
        using var body = CloudRoles.Json($$"""{"items":[{"texts":[{"documentId":"{{Id}}","textHash":"{{hash}}"}],"names":["張文華"]}]}""");
        var line = Assert.Single(await StageReadingWire.ReadTextAsync(bank, body, Ct));

        Assert.DoesNotContain("eventScores", page, StringComparison.Ordinal);
        Assert.Equal(.9f, (float)line["digests"]![0]!["model"]!["entities"]![0]!["events"]![0]!["probability"]!);
        Assert.NotEmpty(reading.Asked);
        Assert.Empty(digesting.Asked.Intersect(reading.Asked));
    }

    private static async Task SubmittedIsPendingAsync(HttpClient bank, bool searched)
    {
        using var submitted = await bank.PostAsync(searched ? "/v1/searches" : "/v1/documents", CloudRoles.Json(searched ? Query : $$"""{"urls":["{{Url}}"]}"""), Ct);
        var head = await HeadAsync(submitted);
        Assert.Equal((HttpStatusCode.OK, Id.ToString()), (submitted.StatusCode, (string?)(searched ? head["results"]![0]! : head["documents"]![0]!["receipt"]!)["documentId"]));
        using var pending = await bank.GetAsync($"/v1/documents/{Id}", Ct);
        Assert.Equal("PENDING", (string?)(await BodyAsync(pending))["document"]!["status"]);
    }

    private async Task OnlyASearchedDocumentIsSweptAsync(HttpClient schedule, HttpClient bank, bool searched)
    {
        _clock.Advance(Services.PublicTextReading.Documents.DocumentReceiver.TransientFor);
        using var swept = await schedule.PostAsync("/internal/sweep", null, Ct);
        using var after = await bank.GetAsync($"/v1/documents/{Id}", Ct);
        Assert.Equal((HttpStatusCode.OK, searched ? HttpStatusCode.NotFound : HttpStatusCode.OK), (swept.StatusCode, after.StatusCode));
    }

    [Fact]
    public async Task A_person_on_a_document_the_bank_gave_is_found_by_name_once_the_index_is_read_again()
    {
        await using var search = CloudRoles.Host("search", _cloud, _clock);
        await using var acquisition = CloudRoles.Host("acquisition", _cloud, _clock, web: CloudRoles.Web(() => (HttpStatusCode.OK, "text/html", Article)));
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search.Server.CreateHandler());
        using var bank = evidence.CreateClient();
        using var queue = acquisition.CreateClient();
        async Task<JsonNode> FoundAsync(string name)
        {
            using var answer = await bank.PostAsync("/v1/lookups", CloudRoles.Json($$"""{"nameForms":["{{name}}"],"subjectKind":"NATURAL_PERSON"}"""), Ct);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            return (await BodyAsync(answer))["persons"]!;
        }

        Assert.Empty((await FoundAsync("張文華")).AsArray());
        using (await bank.PostAsync("/v1/documents", CloudRoles.Json($$"""{"urls":["{{Url}}"]}"""), Ct)) { }
        using (await queue.SendAsync(CloudRoles.Delivery(Assert.Single(_cloud.Tasks).Value, 0), Ct)) { }
        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Empty((await FoundAsync("張文華")).AsArray());
        _clock.Advance(TimeSpan.FromTicks(1));

        var person = Assert.Single((await FoundAsync("張文華")).AsArray())!;
        Assert.Equal((Id.ToString(), $"WEB:{Id}-1", "張文華"), ((string?)person["document"]!["documentId"], (string?)person["person"]!["profileKey"], (string?)person["person"]!["name"]));
        Assert.Empty((await FoundAsync("王大明")).AsArray());
    }

    [Fact]
    public async Task A_document_that_cannot_be_read_is_tried_until_the_queue_s_last_attempt_and_a_body_that_is_no_order_once()
    {
        await using var search = CloudRoles.Host("search", _cloud, _clock);
        var log = new EveryLog();
        await using var acquisition = CloudRoles.Host("acquisition", _cloud, _clock, log: log, web: CloudRoles.Web(() => throw new InvalidOperationException("broken")),
            services: s => s.Configure<TestServerOptions>(o => o.PreserveExecutionContext = true));
        using var client = search.CreateClient();
        using var queue = acquisition.CreateClient();
        using (await client.PostAsync("/internal/documents", CloudRoles.Json($$"""{"urls":["{{Url}}"]}"""), Ct)) { }
        using var attempts = new FlowMeasurements("aml.job.attempts");

        var statuses = await DeliveredAsync(queue, Assert.Single(_cloud.Tasks).Value);

        Assert.Equal([HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK], statuses);
        Assert.Equal(["RETRY", "RETRY", "DEAD_LETTER", "DEAD_LETTER", "DEAD_LETTER", "DEAD_LETTER"], attempts.Seen.Select(a => a.Tags["outcome"]));
        Assert.Equal(["INVALID_PAYLOAD", "INVALID_PAYLOAD", "INVALID_PAYLOAD"], attempts.Seen.Skip(3).Select(a => a.Tags["error_code"]));
        Assert.Equal(DocumentStatus.Failed, (await _cloud.Store().GetAsync(Id, Ct))!.Record.Status);
        Assert.Equal(3, log.Entries.Count(e => e.StartsWith("Warning | Document task: the body is no order; the task is ended", StringComparison.Ordinal)));
        Assert.Equal(3, log.Entries.Count(e => e.StartsWith($"Warning | Document task of {Id}: the attempt failed (", StringComparison.Ordinal)));
        Assert.DoesNotContain(log.Entries, e => e.Contains("司徒標記", StringComparison.Ordinal) || e.Contains(Url, StringComparison.Ordinal));
    }

    private static async Task<List<HttpStatusCode>> DeliveredAsync(HttpClient queue, System.Text.Json.JsonElement task)
    {
        var statuses = new List<HttpStatusCode>();
        foreach (var retries in new[] { 0, 1, 2 })
        {
            using var answer = await queue.SendAsync(CloudRoles.Delivery(task, retries), Ct);
            statuses.Add(answer.StatusCode);
        }
        foreach (var body in new[] { "{\"documentId\":\"司徒標記\"}", "null", $$"""{"documentId":"{{Id}}"}""" })
        {
            using var answer = await queue.PostAsync("/internal/tasks/document", CloudRoles.Json(body), Ct);
            statuses.Add(answer.StatusCode);
        }
        return statuses;
    }

    [Fact]
    public async Task The_sweep_makes_the_task_of_a_document_left_without_one_and_answers_its_counts()
    {
        await using var search = CloudRoles.Host("search", _cloud, _clock);
        using var client = search.CreateClient();
        using (await client.PostAsync("/internal/documents", CloudRoles.Json($$"""{"urls":["{{Url}}"]}"""), Ct)) { }
        _cloud.Tasks.Clear();
        _clock.Advance(TimeSpan.FromMinutes(5));

        using var answer = await client.PostAsync("/internal/sweep", null, Ct);

        Assert.Equal("""{"queued":1,"failed":0,"removed":0,"skipped":0}""", await answer.Content.ReadAsStringAsync(Ct));
        Assert.Single(_cloud.Tasks);
    }
}
