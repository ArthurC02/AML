using System.Diagnostics;
using Aml.Infra.Net;

namespace Aml.Tests.Unit.Host;

[Unit(typeof(ServiceHandler))]
public class ServiceHandlerTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_handler_propagates_no_header_follows_no_redirect_and_keeps_no_cookie(bool useProxy)
    {
        using var handler = ServiceHandler.Create(useProxy);

        Assert.IsType(DistributedContextPropagator.CreateNoOutputPropagator().GetType(), handler.ActivityHeadersPropagator);
        Assert.Equal((useProxy, false, false), (handler.UseProxy, handler.AllowAutoRedirect, handler.UseCookies));
    }
}
