using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using Aml.Services.Cases;
using Aml.Services.Host;
using static Aml.Tests.ApiCalls;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(StoredCases))]
public sealed class CaseViewsApiTests(ApiHost api) : IClassFixture<ApiHost>, IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly HttpClient _client = api.CreateClient();

    public void Dispose() => _client.Dispose();

    private async Task<string> TwoRevisionsAsync(string subjectRef)
    {
        var caseId = await _client.PostAsync("/api/v1/cases", CaseForm(subjectRef, "evt-views", GoldenCaseFiles.Read("GC-03")), Ct).CreatedIdAsync();
        Assert.Equal("2", (await _client.PostAsync($"/api/v1/cases/{caseId}/analyses", Form(GoldenCaseFiles.Read("GC-03")), Ct).JsonAsync()).At("effectiveRevision"));
        return caseId;
    }

    [Fact]
    public async Task A_case_reads_from_summary_to_alert_detail_to_its_revisions()
    {
        var caseId = await TwoRevisionsAsync("s-views");
        var summary = await _client.GetNodeAsync($"/api/v1/cases/{caseId}?view=summary");
        Assert.Equal(("REVIEW", "案件結果 待審核（REVIEW，revision 2）：1 個警示，待審核 1 個", "\"90000031\"", "DJ:90000031"),
            (summary.At("result"), summary.At("conclusion"), summary.At("alerts/0/profileId"), summary.At("alerts/0/profileKey")));

        var alert = await _client.GetNodeAsync(summary.At("alerts/0/link")!);
        Assert.Equal(("4", "\"90000031\"", null), (alert.At("stage3Row"), alert.At("profileId"), alert.At("comparison")));
        var detail = await _client.GetNodeAsync(alert.At("detail")!);
        Assert.Equal(9, detail["comparison"]!.AsArray().Count);
        Assert.Equal(detail.ToJsonString(), (await _client.GetNodeAsync($"/api/v1/cases/{caseId}/alerts/1")).ToJsonString());
        await _client.GetAsync($"/api/v1/cases/{caseId}/alerts/99", Ct).JsonAsync(HttpStatusCode.NotFound);
        Assert.Equal("1", (await _client.GetNodeAsync($"/api/v1/cases/{caseId}/alerts/1?revision=1&view=summary")).At("revision"));
        Assert.Equal("2", (await _client.GetNodeAsync($"/api/v1/cases/{caseId}/alerts/1?view=summary")).At("revision"));

        Assert.Equal([("1", "false"), ("2", "true")], (await _client.GetNodeAsync($"/api/v1/cases/{caseId}/revisions")).AsArray().Select(r => (r.At("revision")!, r.At("effective")!)));
        var revision = await _client.GetNodeAsync(summary.At("revision")!);
        var full = await _client.GetNodeAsync($"/api/v1/cases/{caseId}");
        Assert.Equal((caseId, "2", "1"), (full.At("case/caseId"), full.At("effective/revision"), revision.At("quality/alerts")));
        Assert.Equal(revision.ToJsonString(), full["effective"]!.ToJsonString());
        Assert.Equal(full.ToJsonString(), (await _client.GetNodeAsync($"/api/v1/cases/{caseId}?view=full")).ToJsonString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task A_case_is_found_by_its_subject_and_an_empty_trigger_is_none(string? triggerEventId)
    {
        var subjectRef = $"s-found-{triggerEventId is null}";
        var caseId = await _client.PostAsync("/api/v1/cases", CaseForm(subjectRef, "evt-found", GoldenCaseFiles.Read("GC-03")), Ct).CreatedIdAsync();

        var found = await _client.PostAsJsonAsync("/api/v1/cases/search", new { subjectRef, triggerEventId }, Ct).JsonAsync();

        Assert.Equal(caseId, Assert.Single(found["items"]!.AsArray()).At("caseId"));
    }

    [Fact]
    public async Task A_report_is_an_attachment_nothing_stores_the_same_bytes_each_time_and_is_counted_by_its_view()
    {
        var caseId = await TwoRevisionsAsync("s-report");
        var counted = new ConcurrentBag<(string Instrument, object? View)>();
        using var meters = CountingViews(counted);

        using var report = await _client.GetAsync($"/api/v1/cases/{caseId}/report?revision=1", Ct);
        var headers = report.Content.Headers;
        Assert.Equal((HttpStatusCode.OK, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "attachment", $"case-{caseId}-revision-1.xlsx"),
            (report.StatusCode, headers.ContentType?.MediaType, headers.ContentDisposition?.DispositionType, headers.ContentDisposition?.FileName));
        Assert.NotNull(headers.ContentLength);
        Assert.Equal((0, 0, true, null, null), (headers.ContentEncoding.Count, report.Headers.AcceptRanges.Count, report.Headers.CacheControl?.NoStore, report.Headers.ETag, headers.LastModified));
        Assert.Equal(["nosniff"], report.Headers.GetValues("X-Content-Type-Options"));

        var bytes = await report.Content.ReadAsByteArrayAsync(Ct);
        Assert.Equal(bytes, await _client.GetByteArrayAsync($"/api/v1/cases/{caseId}/report?revision=1&format=xlsx", Ct));
        var full = await _client.GetByteArrayAsync($"/api/v1/cases/{caseId}/report?view=full", Ct);
        Assert.Equal((false, true), (ComparesValues(bytes), ComparesValues(full)));
        Assert.Contains(XlsxSheets.Read(bytes)[0].Rows, row => row[1] == "結論" && row[2]!.Contains("生效 revision 為 2", StringComparison.Ordinal));
        await _client.GetAsync($"/api/v1/cases/{caseId}/report?revision=9", Ct).JsonAsync(HttpStatusCode.NotFound);
        Assert.Equal(["aml.report.duration full,summary,summary", "aml.report.size full,summary,summary", "aml.reports full,summary,summary"],
            counted.GroupBy(m => m.Instrument).Select(g => $"{g.Key} {string.Join(',', g.Select(m => m.View as string).Order())}").Order(StringComparer.Ordinal));
    }

    private static bool ComparesValues(byte[] report) => XlsxSheets.Read(report).Single(s => s.Name == "比對").Rows[0].Contains("受檢對象的值");

    private static MeterListener CountingViews(ConcurrentBag<(string, object?)> counted)
    {
        var meters = new MeterListener { InstrumentPublished = (i, l) => { if (i.Meter.Name == AmlTelemetry.Name && i.Name.StartsWith("aml.report", StringComparison.Ordinal)) l.EnableMeasurementEvents(i); } };
        void Seen<T>(Instrument i, T _, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? __)
        {
            foreach (var t in tags) if (t.Key == "view") counted.Add((i.Name, t.Value));
        }
        meters.SetMeasurementEventCallback<long>(Seen);
        meters.SetMeasurementEventCallback<double>(Seen);
        meters.Start();
        return meters;
    }
}
