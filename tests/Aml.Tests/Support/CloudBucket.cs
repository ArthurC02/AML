using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Aml.Tests;

internal sealed class CloudBucket(TimeProvider clock)
{
    private readonly SortedDictionary<string, (long Generation, byte[] Content, DateTimeOffset CreatedAt, string? CustomTime)> _objects = new(StringComparer.Ordinal);
    private long _generation = 1000;

    public IReadOnlyList<string> Names => [.. _objects.Keys];

    public string? CustomTimeOf(string name) => _objects[name].CustomTime;

    public string[] State() => [.. _objects.Select(o => o.Key.StartsWith("documents/", StringComparison.Ordinal) ? $"{o.Key} {o.Value.CustomTime} {WithoutMarker(o.Value.Content)}" : o.Key)];

    public void RunLifecycle()
    {
        foreach (var name in _objects.Where(o => o.Key.StartsWith("documents/", StringComparison.Ordinal) && o.Value.CustomTime is { } time
            && clock.GetUtcNow() - DateTimeOffset.Parse(time, CultureInfo.InvariantCulture) >= TimeSpan.FromDays(2)).Select(o => o.Key).ToList())
            _objects.Remove(name);
    }

    public HttpResponseMessage Read(string name)
    {
        if (!_objects.TryGetValue(name, out var there)) return new(HttpStatusCode.NotFound);
        var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(there.Content) };
        answer.Headers.Add("x-goog-generation", Text(there.Generation));
        return answer;
    }

    public HttpResponseMessage Write(string name, Dictionary<string, string> query, (byte[] Content, string? CustomTime) upload) =>
        Refused(name, query) ? new(HttpStatusCode.PreconditionFailed) : Write(name, upload.Content, upload.CustomTime);

    public HttpResponseMessage Write(string name, byte[] body, string? customTime)
    {
        _objects[name] = (++_generation, body, clock.GetUtcNow(), customTime);
        return Json(new { name, generation = Text(_generation) });
    }

    public HttpResponseMessage Delete(string name, Dictionary<string, string> query) =>
        !_objects.ContainsKey(name) ? new(HttpStatusCode.NotFound) : Refused(name, query) ? new(HttpStatusCode.PreconditionFailed) : Delete(name);

    public HttpResponseMessage List(string prefix, Dictionary<string, string> query)
    {
        var after = query.GetValueOrDefault("pageToken", "");
        var found = _objects.Where(o => o.Key.StartsWith(prefix, StringComparison.Ordinal) && string.CompareOrdinal(o.Key, after) > 0
            && (!query.TryGetValue("endOffset", out var end) || string.CompareOrdinal(o.Key, end) < 0)).ToList();
        var items = found.Take(2).Select(o => new { name = o.Key, generation = Text(o.Value.Generation), timeCreated = o.Value.CreatedAt });
        return found.Count == 0 ? Json(new { }) : found.Count <= 2 ? Json(new { items }) : Json(new { items, nextPageToken = found[1].Key });
    }

    public static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };

    private HttpResponseMessage Delete(string name)
    {
        _objects.Remove(name);
        return new(HttpStatusCode.NoContent);
    }

    private bool Refused(string name, Dictionary<string, string> query) =>
        query.TryGetValue("ifGenerationMatch", out var match) && match != Text(_objects.TryGetValue(name, out var there) ? there.Generation : 0);

    private static string Text(long generation) => generation.ToString(CultureInfo.InvariantCulture);

    private static string WithoutMarker(byte[] content) =>
        string.Join(',', JsonDocument.Parse(content).RootElement.EnumerateObject().Where(p => p.Name != "marker").Select(p => p.ToString()));
}
