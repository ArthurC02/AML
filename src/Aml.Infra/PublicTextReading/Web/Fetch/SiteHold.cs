namespace Aml.Infra.PublicTextReading.Web.Fetch;

internal sealed class SiteHold(Sites owner, Site host, SemaphoreSlim gate) : IDisposable
{
    public Site Site => host;

    public void Dispose()
    {
        gate.Release();
        owner.Leave(host);
    }
}
