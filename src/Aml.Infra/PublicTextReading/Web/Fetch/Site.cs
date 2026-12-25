namespace Aml.Infra.PublicTextReading.Web.Fetch;

/// <summary>One site's state (external-sources.md#fetching), read and written only holding <see cref="Sites"/>' hosts gate.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "The gates never create a wait handle; a dropped site's gates are left to the collector.")]
internal sealed class Site(string authority)
{
    public string Authority => authority;
    public readonly SemaphoreSlim Gate = new(1, 1), RobotsGate = new(1, 1);
    public Robots? Robots;
    public DateTimeOffset RobotsUntil, Next;
    public int Users;
}
