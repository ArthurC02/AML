using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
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

    public async IAsyncEnumerable<(string ReadingKey, NewsReading Reading)> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, [EnumeratorCancellation] CancellationToken ct)
    {
        DropExpired();
        var contents = requests.ToDictionary(r => r.ReadingKey, r => ContentKey(r, asOf), StringComparer.Ordinal);
        var held = contents.Select(c => (c.Key, kept.GetValueOrDefault(c.Value).Reading)).Where(h => h.Reading is not null).ToDictionary(StringComparer.Ordinal);
        foreach (var (key, reading) in held) yield return (key, reading);
        await foreach (var (key, reading) in inner.ReadAsync([.. requests.Where(r => !held.ContainsKey(r.ReadingKey))], asOf, ct).ConfigureAwait(false))
        {
            Keep(contents[key], reading);
            yield return (key, reading);
        }
    }

    private void Keep(string content, NewsReading reading)
    {
        if (reading.IsWhole() && kept.Count < MaxKept) kept[content] = (reading, clock.GetUtcNow() + KeptFor);
    }

    private void DropExpired()
    {
        var now = clock.GetUtcNow();
        foreach (var expired in kept.Where(k => k.Value.Until <= now)) kept.TryRemove(expired);
    }

    public static string ContentKey(NewsStageRequest request, DateOnly asOf)
    {
        int? latestYear = request.PublishedOn is null || request.PublishedOn.Count < request.Texts.Count || request.PublishedOn.Any(d => d is null) ? asOf.Year : null;
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { request.Texts, request.Names, request.PublishedOn, request.DigestOnly, latestYear }, AmlJson.Options)));
    }
}
