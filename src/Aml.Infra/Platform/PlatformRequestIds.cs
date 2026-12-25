using System.Diagnostics;
using System.Security.Cryptography;

namespace Aml.Infra.Platform;

public sealed class PlatformRequestIds(Action<string, string> sending) : DelegatingHandler
{
    public const string Header = "X-Request-Id";

    public const string Tag = "aml.platform.request_id";

    private const int Length = 32;

    public static string NewId() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(Length / 2));

    public static bool IsWellFormed(string? id) => id is { Length: Length } && id.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var id = NewId();
        request.Headers.Add(Header, id);
        Activity.Current?.SetTag(Tag, id);
        sending(Operation(request.Method, request.RequestUri?.AbsolutePath ?? ""), id);
        return base.SendAsync(request, cancellationToken);
    }

    public static string Operation(HttpMethod method, string path)
    {
        var at = path.LastIndexOf("/v1/", StringComparison.Ordinal);
        var rest = at < 0 ? "" : path[(at + "/v1/".Length)..];
        var document = rest.StartsWith("documents/", StringComparison.Ordinal) && rest != "documents/lookup";
        return (method.Method, rest) switch
        {
            ("POST", "readings") => "readText",
            ("POST", "documents") => "readUrls",
            ("POST", "documents/lookup") => "getDocuments",
            ("GET", _) when document => "getDocument",
            ("POST", "searches") => "searchWeb",
            ("POST", "lookups") => "lookupPersons",
            _ => "other",
        };
    }
}
