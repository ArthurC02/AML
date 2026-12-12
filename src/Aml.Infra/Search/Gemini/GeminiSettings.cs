namespace Aml.Infra.Search.Gemini;

/// <summary>Its text never shows the key.</summary>
public sealed record GeminiSettings(string ApiKey, string Model, Uri BaseUrl, TimeSpan Timeout)
{
    public const string DefaultBaseUrl = "https://generativelanguage.googleapis.com/";

    /// <summary>The redirect links' resolution included.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    public override string ToString() => $"GeminiSettings {{ Model = {Model}, BaseUrl = {BaseUrl}, Timeout = {Timeout} }}";

    /// <summary>Null when no provider is set. A bad setting stops the start, the key never in the message; a key is refused,
    /// never trimmed, even without a provider.</summary>
    public static GeminiSettings? Read(string? provider, string? apiKey, string? model, string? baseUrl, TimeSpan? timeout = null)
    {
        if (apiKey is not null && string.IsNullOrWhiteSpace(apiKey)) throw new InvalidOperationException("Search:Gemini:ApiKey is set but empty.");
        if (apiKey is not null && !IsHeaderValue(apiKey)) throw new InvalidOperationException("Search:Gemini:ApiKey must be visible ASCII characters with no white space.");
        if (string.IsNullOrWhiteSpace(provider)) return null;
        if (!provider.Equals("gemini", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Search:Provider names an unknown provider; the one built is \"gemini\".");
        if (apiKey is null) throw new InvalidOperationException("Search:Provider is gemini but Search:Gemini:ApiKey is not set.");
        if (string.IsNullOrWhiteSpace(model)) throw new InvalidOperationException("Search:Provider is gemini but Search:Gemini:Model is not set.");
        if (!(char.IsAsciiLetterOrDigit(model[0]) && model.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')))
            throw new InvalidOperationException("Search:Gemini:Model must be a model name of letters, digits, '.', '-' and '_'.");
        if (!Uri.TryCreate(string.IsNullOrEmpty(baseUrl) ? DefaultBaseUrl : baseUrl, UriKind.Absolute, out var root) || root.Scheme != Uri.UriSchemeHttps
            || root.UserInfo.Length > 0 || root.Query.Length > 0 || root.Fragment.Length > 0)
            throw new InvalidOperationException("Search:Gemini:BaseUrl must be an absolute https URL without user info, query or fragment.");
        // The operation's path is resolved under the root, so the root ends with '/'.
        if (!root.AbsolutePath.EndsWith('/')) root = new Uri(root.GetLeftPart(UriPartial.Path) + "/");
        if (timeout is { } t && t <= TimeSpan.Zero) throw new InvalidOperationException("Search:TimeoutSeconds must be above zero.");
        return new GeminiSettings(apiKey, model, root, timeout ?? DefaultTimeout);
    }

    public static bool IsHeaderValue(string value) => value.Length > 0 && value.All(c => c is > ' ' and < '\u007f');
}
