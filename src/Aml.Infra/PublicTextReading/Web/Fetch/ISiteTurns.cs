namespace Aml.Infra.PublicTextReading.Web.Fetch;

/// <summary>A site's delay kept among several fetching processes (external-sources.md#among-instances). Without one, the
/// delay <see cref="Sites"/> keeps in the process is the only one.</summary>
public interface ISiteTurns
{
    /// <summary>Returns when one request may be sent to the site at once. False: no turn can be had in the time a fetch may
    /// wait, or it cannot be known, and nothing may be sent.</summary>
    /// <param name="gap">The time from this request to the site's next.</param>
    /// <param name="gapKnown">False for a robots.txt request, whose site may ask for a longer gap than the fetcher knows yet.</param>
    Task<bool> TakeAsync(string authority, TimeSpan gap, bool gapKnown, CancellationToken ct);
}
