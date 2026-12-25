using System.Buffers.Text;
using System.Text;

namespace Aml.Tests;

/// <summary>An identity token as Google writes one: a JWT whose payload carries its expiry; the signature is invented.</summary>
public static class TestJwt
{
    public static string Expiring(DateTimeOffset at, string mark = "SECRET")
    {
        var payload = Base64Url.EncodeToString(Encoding.UTF8.GetBytes($$"""{"aud":"a","exp":{{at.ToUnixTimeSeconds()}}}"""));
        return $"head.{payload}.{mark}";
    }
}
