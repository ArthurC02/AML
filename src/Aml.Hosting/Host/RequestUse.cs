using Microsoft.AspNetCore.Http;

namespace Aml.Hosting.Host;

public sealed class RequestUse
{
    public string? Caller { get; set; }

    public int? Units { get; set; }

    public static RequestUse Of(HttpContext context)
    {
        if (context.Features.Get<RequestUse>() is not { } use) context.Features.Set(use = new());
        return use;
    }
}
