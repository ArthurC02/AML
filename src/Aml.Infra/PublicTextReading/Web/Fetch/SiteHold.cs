namespace Aml.Infra.PublicTextReading.Web.Fetch;

/// <summary>A fetch holding one gate of one site; disposing it releases the gate and leaves the site.</summary>
internal sealed class SiteHold(Sites owner, Site host, SemaphoreSlim gate) : IDisposable
{
    public Site Site => host;

    public void Dispose()
    {
        gate.Release();
        owner.Leave(host);
    }
}
