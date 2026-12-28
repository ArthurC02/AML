using System.Diagnostics;

namespace Aml.Infra.Net;

public static class ServiceHandler
{
    public static SocketsHttpHandler Create(bool useProxy = true) => new()
    {
        UseProxy = useProxy,
        ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    };
}
