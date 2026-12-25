using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Pages;
using Aml.Infra.PublicTextReading.Web.Fetch;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Fetch;

/// <summary>A site's turns as one object a site, sites/&lt;sha256 of the authority&gt;, changed only under its generation
/// (external-sources.md#among-instances): a turn is reserved ahead by the write that lands, then waited for.</summary>
public sealed class BucketSiteTurns(GoogleApi api, CloudPageSettings settings, TimeProvider clock) : ISiteTurns
{
    /// <summary>How late a request may be sent in its turn, the reserving write's own time included; the next turn is counted
    /// from the end of it, so a late request is still a whole gap from the next.</summary>
    public static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(500);

    /// <summary>For one turn: one Crawl-delay at its most and half as much again. A fetch takes at least two turns; what ends
    /// them together is the attempt's own time limit.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(90);

    /// <summary>Further ahead than any instance reserves (<see cref="MaxWait"/> and the slack), by its own clock and by one that
    /// is over a minute ahead of this.</summary>
    public static readonly TimeSpan Impossible = 2 * MaxWait;

    /// <summary>A bound and no more: a fetch that loses each try is transient, and its job tries again.</summary>
    public const int Tries = 10;

    /// <param name="Until">The latest the request of this turn is sent.</param>
    /// <param name="Gap">What the next request must keep from it.</param>
    /// <param name="By">Tells two takers' otherwise equal turns apart: the bucket takes equal bytes for one write sent twice.</param>
    private sealed record Turn(DateTimeOffset Until, TimeSpan Gap, Guid By);

    private readonly ObjectBucket bucket = new(api, settings.Bucket);

    private static string NameOf(string authority) => "sites/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(authority.ToLowerInvariant())));

    public async Task<bool> TakeAsync(string authority, TimeSpan gap, bool gapKnown, CancellationToken ct)
    {
        try
        {
            return await TakeAnyAsync(NameOf(authority), gap, gapKnown, ct).ConfigureAwait(false);
        }
        // Not the delay kept in the process instead: each instance would then fetch at the site's full rate. Any other
        // answer (403: a right not given) is a fault to be seen, not waited out.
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

    // Null, to be written over: what no instance can have written would otherwise keep the site from every one of them.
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

    // Null: another's write landed first, or the turn had passed when it could be used.
    private async Task<bool?> TryTakeAsync(string name, TimeSpan gap, bool gapKnown, CancellationToken ct)
    {
        var stored = await bucket.ReadAsync(name, ct).ConfigureAwait(false);
        var now = clock.GetUtcNow();
        var last = stored is null ? null : LastTurn(stored.Content, now);
        var longer = last is not null && last.Gap > gap ? last.Gap : gap;
        var at = last is not null && last.Until + longer > now ? last.Until + longer : now;
        // Before the write, so a turn nobody will wait for is never reserved.
        if (at - now > MaxWait) return false;
        var turn = new Turn(at + Slack, gapKnown ? gap : longer, Guid.NewGuid());
        if (await bucket.WriteAsync(name, JsonSerializer.SerializeToUtf8Bytes(turn), stored?.Generation ?? 0, ct, customTime: turn.Until).ConfigureAwait(false) is null) return null;
        var wait = at - clock.GetUtcNow();
        if (wait > TimeSpan.Zero) await Task.Delay(wait, clock, ct).ConfigureAwait(false);
        return clock.GetUtcNow() <= turn.Until ? true : null;
    }
}
