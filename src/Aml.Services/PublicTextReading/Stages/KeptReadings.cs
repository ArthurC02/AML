using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.PublicTextReading;

namespace Aml.Services.PublicTextReading.Stages;

public sealed class KeptReadings(INewsStageReadings inner, TimeProvider clock) : INewsStageReadings
{
    public static readonly TimeSpan KeptFor = TimeSpan.FromHours(1);

    public const int MaxKept = 5_000;

    private readonly ConcurrentDictionary<string, (NewsReading Reading, DateTimeOffset Until)> kept = new(StringComparer.Ordinal);

    public bool ReadsDigests => inner.ReadsDigests;

    public async Task<IReadOnlyDictionary<string, NewsReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct)
    {
        DropExpired();
        var contents = requests.ToDictionary(r => r.ReadingKey, r => Content(r, asOf), StringComparer.Ordinal);
        var held = contents.Select(c => (c.Key, kept.GetValueOrDefault(c.Value).Reading)).Where(h => h.Reading is not null).ToDictionary(h => h.Key, h => h.Reading, StringComparer.Ordinal);
        var asked = requests.Where(r => !held.ContainsKey(r.ReadingKey)).ToList();
        if (asked.Count == 0) return held;

        var answered = await inner.ReadAsync(asked, asOf, ct).ConfigureAwait(false);
        foreach (var (key, reading) in answered.Where(a => a.Value.IsWhole()).Take(MaxKept - kept.Count)) kept[contents[key]] = (reading, clock.GetUtcNow() + KeptFor);
        return held.Concat(answered).ToDictionary(StringComparer.Ordinal);
    }

    private void DropExpired()
    {
        var now = clock.GetUtcNow();
        foreach (var expired in kept.Where(k => k.Value.Until <= now)) kept.TryRemove(expired);
    }

    private static string Content(NewsStageRequest request, DateOnly asOf) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { request.Texts, request.Names, request.PublishedOn, request.DigestOnly, asOf }, AmlJson.Options)));
}
