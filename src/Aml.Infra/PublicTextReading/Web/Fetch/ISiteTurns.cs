namespace Aml.Infra.PublicTextReading.Web.Fetch;

public interface ISiteTurns
{
    Task<bool> TakeAsync(string authority, TimeSpan gap, bool gapKnown, CancellationToken ct);
}
