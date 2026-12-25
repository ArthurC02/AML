using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Infra.PublicTextReading.Web.Fetch;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Fetch;

public sealed class BucketSiteTurns(GoogleApi api, CloudDocumentSettings settings, TimeProvider clock) : ISiteTurns
{
    public static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(500);

    public static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(90);

    public static readonly TimeSpan Impossible = 2 * MaxWait;

    public const int Tries = 10;

    private sealed record Turn(DateTimeOffset Until, TimeSpan Gap, Guid By);

    private readonly ObjectBucket bucket = new(api, settings.Bucket);

    private static string NameOf(string authority) => "sites/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(authority.ToLowerInvariant())));

    public async Task<bool> TakeAsync(string authority, TimeSpan gap, bool gapKnown, CancellationToken ct)
    {
        try
        {
            return await TakeAnyAsync(NameOf(authority), gap, gapKnown, ct).ConfigureAwait(false);
        }
        catch (GoogleApiException e) when (e.Status is null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError)
        {
            return false;
        }
    }

    private async Task<bool> TakeAnyAsync(string name, TimeSpan gap, bool gapKnown, CancellationToken ct)
    {
        bool? taken = null;
        for (var tried = 0; taken is null && tried < Tries; tried++) taken = await TryTakeAsync(name, gap, gapKnown, ct).ConfigureAwait(false);
        return taken ?? false;
    }

    private static Turn? LastTurn(byte[] content, DateTimeOffset now)
    {
        try
        {
            return JsonSerializer.Deserialize<Turn>(content) is { } turn && turn.Until - now <= Impossible && turn.Gap <= MaxWait ? turn : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<bool?> TryTakeAsync(string name, TimeSpan gap, bool gapKnown, CancellationToken ct)
    {
        var stored = await bucket.ReadAsync(name, ct).ConfigureAwait(false);
        var now = clock.GetUtcNow();
        var last = stored is null ? null : LastTurn(stored.Content, now);
        var longer = last is not null && last.Gap > gap ? last.Gap : gap;
        var at = last is not null && last.Until + longer > now ? last.Until + longer : now;
        if (at - now > MaxWait) return false;
        var turn = new Turn(at + Slack, gapKnown ? gap : longer, Guid.NewGuid());
        if (await bucket.WriteAsync(name, JsonSerializer.SerializeToUtf8Bytes(turn), stored?.Generation ?? 0, ct, customTime: turn.Until).ConfigureAwait(false) is null) return null;
        var wait = at - clock.GetUtcNow();
        if (wait > TimeSpan.Zero) await Task.Delay(wait, clock, ct).ConfigureAwait(false);
        return clock.GetUtcNow() <= turn.Until ? true : null;
    }
}
