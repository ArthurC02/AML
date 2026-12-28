using System.Buffers.Text;
using System.Text;

namespace Aml.Tests;

public static class TestJwt
{
    public static string Naming(string account) => $"head.{Base64Url.EncodeToString(Encoding.UTF8.GetBytes($$"""{"email":"{{account}}"}"""))}.removed";

    public static string Expiring(DateTimeOffset at, string mark = "SECRET")
    {
        var payload = Base64Url.EncodeToString(Encoding.UTF8.GetBytes($$"""{"aud":"a","exp":{{at.ToUnixTimeSeconds()}}}"""));
        return $"head.{payload}.{mark}";
    }
}
