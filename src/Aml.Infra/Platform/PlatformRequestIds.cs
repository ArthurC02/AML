using System.Diagnostics;
using System.Security.Cryptography;

namespace Aml.Infra.Platform;

/// <summary>Gives every call of the bank's clients to the platform an id the bank makes (platform-contract.md#request-id), given to
/// <paramref name="sending"/> (operation, id) before the request is sent, so a call that timed out after the platform did the work
/// is still joined inside the bank. Random, derived from nothing: a trace id or anything of the Case would tie a Case's calls
/// together on the platform.</summary>
public sealed class PlatformRequestIds(Action<string, string> sending) : DelegatingHandler
{
    public const string Header = "X-Request-Id";

    public const string Tag = "aml.platform.request_id";

    private const int Length = 32;

    public static string NewId() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(Length / 2));

    /// <summary>The only shape the platform records; anything else a caller sends is untrusted text.</summary>
    public static bool IsWellFormed(string? id) => id is { Length: Length } && id.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var id = NewId();
        request.Headers.Add(Header, id);
        Activity.Current?.SetTag(Tag, id);
        sending(Operation(request.Method, request.RequestUri?.AbsolutePath ?? ""), id);
        return base.SendAsync(request, cancellationToken);
    }

    /// <summary>The operation by its method and path (platform-contract.md#operations), never the path itself: it holds a page id.</summary>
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
            ("DELETE", _) when document => "releaseDocument",
            ("POST", "searches") => "searchWeb",
            _ => "other",
        };
    }
}
