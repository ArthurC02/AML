using System.Net;
using System.Text.Json;

namespace Aml.Tests;

internal sealed class CloudFacts
{
    private readonly HashSet<string> _jobs = new(StringComparer.Ordinal);

    public List<Dictionary<string, string>> Rows { get; } = [];

    public HttpResponseMessage Insert(string body)
    {
        var id = JsonDocument.Parse(body).RootElement.GetProperty("jobReference").GetProperty("jobId").GetString()!;
        if (!_jobs.Add(id)) return new(HttpStatusCode.Conflict);
        var facts = FactStoreStub.Parameters(body);
        var sql = FactStoreStub.Query(body).GetProperty("query").GetString()!;
        if (facts.ContainsKey("reason")) Remove(facts, sql);
        else if (Instant(sql, "`removed_at` >=") is not { } readAt) Rows.Add(facts);
        else if (string.CompareOrdinal(RemovedAt(facts["document_key"]), readAt) < 0)
        {
            Forget(facts["document_key"], f => f.ContainsKey("tombstone"));
            Rows.Add(facts);
        }
        return new(HttpStatusCode.OK);
    }

    public HttpResponseMessage Job(string name) =>
        _jobs.Contains(name) ? new(HttpStatusCode.OK) { Content = new StringContent(FactStoreStub.Done) } : new(HttpStatusCode.NotFound);

    public HttpResponseMessage Table(string name)
    {
        var rows = Rows.Where(f => f.ContainsKey(name)).SelectMany(f => JsonDocument.Parse(f[name]).RootElement.EnumerateArray()).Select(r => TableStub.Cells(r.GetRawText())).ToList();
        return new(HttpStatusCode.OK) { Content = new StringContent($$"""{"totalRows":"{{rows.Count}}","rows":[{{string.Join(',', rows)}}]}""") };
    }

    private static string? Instant(string sql, string condition) => sql.Split($"{condition} TIMESTAMP '") is [_, var rest, ..] ? rest.Split('\'')[0] : null;

    private string? RemovedAt(string document) => Rows.SingleOrDefault(f => f["document_key"] == document && f.ContainsKey("tombstone"))?["removed_at"];

    private void Remove(Dictionary<string, string> removal, string sql)
    {
        var (document, at) = (removal["document_key"], Instant(sql, "SELECT @document_key,")!);
        var read = Rows.Where(f => f["document_key"] == document && f.ContainsKey("document")).Select(f => JsonDocument.Parse(f["document"]).RootElement[0].GetProperty("fetched_at").GetString());
        if (Instant(sql, "`fetched_at` >") is { } since && read.Any(r => string.CompareOrdinal(r, since) > 0)) return;
        var earlier = RemovedAt(document);
        (removal["tombstone"], removal["removed_at"]) = ($$"""[{"document_key":"{{document}}"}]""", string.CompareOrdinal(earlier, at) > 0 ? earlier! : at);
        Forget(document, _ => true);
        Rows.Add(removal);
    }

    private void Forget(string document, Predicate<Dictionary<string, string>> which) => Rows.RemoveAll(f => f["document_key"] == document && which(f));
}
