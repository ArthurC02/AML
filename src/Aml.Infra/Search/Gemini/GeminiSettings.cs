using System.Diagnostics.CodeAnalysis;

namespace Aml.Infra.Search.Gemini;

/// <summary>Its text never shows the key. <paramref name="ApiKey"/> null: Vertex AI, called as this host's own Google identity.</summary>
public sealed record GeminiSettings(string? ApiKey, string Model, Uri BaseUrl, TimeSpan Timeout)
{
    public const string DefaultBaseUrl = "https://generativelanguage.googleapis.com/";

    public bool OnVertex => ApiKey is null;

    public Uri GenerateContentUrl => new(BaseUrl, $"{(OnVertex ? "" : "v1beta/")}models/{Model}:generateContent");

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
            throw new InvalidOperationException("Search:Provider names an unknown provider; those built are \"gemini\" and \"vertex\".");
        if (apiKey is null) throw new InvalidOperationException("Search:Provider is gemini but Search:Gemini:ApiKey is not set.");
        RequireModel(model, "gemini", "Search:Gemini:Model");
        if (!Uri.TryCreate(string.IsNullOrEmpty(baseUrl) ? DefaultBaseUrl : baseUrl, UriKind.Absolute, out var root) || root.Scheme != Uri.UriSchemeHttps
            || root.UserInfo.Length > 0 || root.Query.Length > 0 || root.Fragment.Length > 0)
            throw new InvalidOperationException("Search:Gemini:BaseUrl must be an absolute https URL without user info, query or fragment.");
        // The operation's path is resolved under the root, so the root ends with '/'.
        if (!root.AbsolutePath.EndsWith('/')) root = new Uri(root.GetLeftPart(UriPartial.Path) + "/");
        return new GeminiSettings(apiKey, model, root, Checked(timeout));
    }

    public static bool NamesVertex(string? provider) => string.Equals(provider, "vertex", StringComparison.OrdinalIgnoreCase);

    /// <summary>The location is where the query, which holds a customer's name, is asked: it is required and has no default.</summary>
    public static GeminiSettings ReadVertex(string? project, string? location, string? model, TimeSpan? timeout = null)
    {
        if (string.IsNullOrWhiteSpace(project)) throw new InvalidOperationException("Search:Provider is vertex but GoogleCloud:Project is not set.");
        if (!project.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-'))
            throw new InvalidOperationException("GoogleCloud:Project must be a project id of lower-case letters, digits and '-'.");
        if (string.IsNullOrWhiteSpace(location)) throw new InvalidOperationException("Search:Provider is vertex but Search:Vertex:Location is not set.");
        RequireModel(model, "vertex", "Search:Vertex:Model");
        return new GeminiSettings(null, model, new Uri($"https://{VertexHost(location)}/v1/projects/{project}/locations/{location}/publishers/google/"), Checked(timeout));
    }

    private static string VertexHost(string location) => location switch
    {
        "global" => "aiplatform.googleapis.com",
        "us" or "eu" => $"aiplatform.{location}.rep.googleapis.com",
        _ when location.Contains('-') && char.IsAsciiLetterLower(location[0]) && location.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-')
            => $"{location}-aiplatform.googleapis.com",
        _ => throw new InvalidOperationException("Search:Vertex:Location must be a region such as asia-east1, us, eu or global."),
    };

    private static void RequireModel([NotNull] string? model, string provider, string setting)
    {
        if (string.IsNullOrWhiteSpace(model)) throw new InvalidOperationException($"Search:Provider is {provider} but {setting} is not set.");
        if (!(char.IsAsciiLetterOrDigit(model[0]) && model.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')))
            throw new InvalidOperationException($"{setting} must be a model name of letters, digits, '.', '-' and '_'.");
    }

    private static TimeSpan Checked(TimeSpan? timeout) =>
        timeout is { } t && t <= TimeSpan.Zero ? throw new InvalidOperationException("Search:TimeoutSeconds must be above zero.") : timeout ?? DefaultTimeout;

    public static bool IsHeaderValue(string value) => value.Length > 0 && value.All(c => c is > ' ' and < '\u007f');
}
