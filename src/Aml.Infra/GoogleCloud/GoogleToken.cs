using System.Buffers.Text;
using System.Text.Json;

namespace Aml.Infra.GoogleCloud;

/// <summary>A token and when it expires, read from each answer that gives one. No record: a record's text would show the token.</summary>
internal sealed class GoogleToken
{
    private GoogleToken(string? value, DateTimeOffset expires) =>
        (Value, Expires) = value is { Length: > 0 } && value.All(c => c is > ' ' and < '\u007f') ? (value, expires) : throw new FormatException();

    public string Value { get; }

    public DateTimeOffset Expires { get; }

    /// <summary>The metadata server's and the token exchange's.</summary>
    public static GoogleToken OAuth(string json, DateTimeOffset now) =>
        Read(json, answer => new GoogleToken(answer.GetProperty("access_token").GetString(), now.AddSeconds(answer.GetProperty("expires_in").GetInt32())));

    /// <summary>generateAccessToken's.</summary>
    public static GoogleToken Impersonated(string json) =>
        Read(json, answer => new GoogleToken(answer.GetProperty("accessToken").GetString(), answer.GetProperty("expireTime").GetDateTimeOffset()));

    /// <summary>generateIdToken's.</summary>
    public static GoogleToken ImpersonatedIdentity(string json) => Identity(Read(json, answer => answer.GetProperty("token").GetString() ?? ""));

    /// <summary>A JWT, which carries its own expiry; its signature is its receiver's to check.</summary>
    public static GoogleToken Identity(string jwt) =>
        Read(Payload(jwt), claims => new GoogleToken(jwt, DateTimeOffset.FromUnixTimeSeconds(claims.GetProperty("exp").GetInt64())));

    private static string Payload(string jwt)
    {
        try
        {
            return jwt.Split('.') is [_, var payload, _] ? System.Text.Encoding.UTF8.GetString(Base64Url.DecodeFromChars(payload)) : "";
        }
        catch (FormatException)
        {
            return "";
        }
    }

    // No inner exception: a parser's message can quote what it read.
    private static T Read<T>(string json, Func<JsonElement, T> read)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return read(document.RootElement);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException)
        {
            throw new GoogleApiException(null, "Google's answer holds no token this host can read.");
        }
    }
}
