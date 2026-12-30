using System.Buffers.Text;
using System.Text.Json;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Infra.GoogleCloud;

internal sealed class GoogleToken
{
    private GoogleToken(string? value, DateTimeOffset expires) =>
        (Value, Expires) = value is { Length: > 0 } && value.All(TextCharacters.IsVisibleAscii) ? (value, expires) : throw new FormatException();

    public string Value { get; }

    public DateTimeOffset Expires { get; }

    public static GoogleToken OAuth(string json, DateTimeOffset now) =>
        Read(json, answer => new GoogleToken(answer.GetProperty("access_token").GetString(), now.AddSeconds(answer.GetProperty("expires_in").GetInt32())));

    public static GoogleToken Impersonated(string json) =>
        Read(json, answer => new GoogleToken(answer.GetProperty("accessToken").GetString(), answer.GetProperty("expireTime").GetDateTimeOffset()));

    public static GoogleToken ImpersonatedIdentity(string json) => Identity(Read(json, answer => answer.GetProperty("token").GetString() ?? ""));

    public static GoogleToken Identity(string jwt) =>
        Read(Payload(jwt), claims => new GoogleToken(jwt, DateTimeOffset.FromUnixTimeSeconds(claims.GetProperty("exp").GetInt64())));

    public static string? Email(string jwt) => Read(Payload(jwt), claims => claims.GetProperty("email").GetString());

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
