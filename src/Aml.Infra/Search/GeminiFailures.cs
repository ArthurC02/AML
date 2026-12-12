using System.Text.Json;
using Aml.Core.Search;
using Aml.Infra.PublicTextReading.Web;

namespace Aml.Infra.Search;

internal static class GeminiFailures
{
    private const int MaxErrorBytes = 64 * 1024;

    // The query's only for INVALID_ARGUMENT without a host reason (an invalid key is INVALID_ARGUMENT with
    // API_KEY_INVALID); a 400 not known to be either is retried, never blamed on the query or the settings.
    public static async Task<Exception> BadRequestAsync(HttpResponseMessage reply, CancellationToken ct)
    {
        var (error, reason) = await ErrorAsync(reply, ct).ConfigureAwait(false);
        if (reason is not null && HostReasons.Contains(reason)) return new WebSearchProviderFaultException($"Gemini refused this host's request with 400 ({reason}).");
        if (error == "FAILED_PRECONDITION") return new WebSearchProviderFaultException("Gemini refused this host's request with 400 (FAILED_PRECONDITION).");
        if (error == "INVALID_ARGUMENT") return new WebSearchRejectedException("Gemini refused the query with 400.");
        return new WebSearchUnavailableException($"Gemini answered 400 with an error it could not classify ({error ?? "none readable"}).");
    }

    // So a message never carries free text.
    public static string Code(string? value) => value is { Length: > 0 and <= 40 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? value : "?";

    // google/api/error_reason.proto (googleapis/googleapis): each about the caller, none about the request's content.
    private static readonly HashSet<string> HostReasons = new(StringComparer.Ordinal)
    {
        "SERVICE_DISABLED", "BILLING_DISABLED", "API_KEY_INVALID", "API_KEY_SERVICE_BLOCKED", "RATE_LIMIT_EXCEEDED",
        "RESOURCE_QUOTA_EXCEEDED", "API_KEY_HTTP_REFERRER_BLOCKED", "API_KEY_IP_ADDRESS_BLOCKED", "API_KEY_ANDROID_APP_BLOCKED",
        "LOCATION_TAX_POLICY_VIOLATED", "USER_PROJECT_DENIED", "CONSUMER_SUSPENDED", "API_KEY_IOS_APP_BLOCKED", "CONSUMER_INVALID",
        "SECURITY_POLICY_VIOLATED", "ACCESS_TOKEN_EXPIRED", "ACCESS_TOKEN_SCOPE_INSUFFICIENT", "ACCOUNT_STATE_INVALID",
        "ACCESS_TOKEN_TYPE_UNSUPPORTED", "CREDENTIALS_MISSING", "RESOURCE_PROJECT_INVALID", "SESSION_COOKIE_INVALID",
        "USER_BLOCKED_BY_ADMIN", "RESOURCE_USAGE_RESTRICTION_VIOLATED", "SYSTEM_PARAMETER_UNSUPPORTED", "ORG_RESTRICTION_VIOLATION",
        "ORG_RESTRICTION_HEADER_INVALID", "SERVICE_NOT_VISIBLE", "GCP_SUSPENDED", "LOCATION_POLICY_VIOLATED", "MISSING_ORIGIN",
        "OVERLOADED_CREDENTIALS", "LOCATION_ORG_POLICY_VIOLATED", "TLS_ORG_POLICY_VIOLATED", "EMULATOR_QUOTA_EXCEEDED",
        "CREDENTIAL_ANDROID_APP_INVALID", "IAM_PERMISSION_DENIED", "JWT_TOKEN_INVALID", "CREDENTIAL_TYPE_UNSUPPORTED",
        "ACCOUNT_TYPE_UNSUPPORTED", "ENDPOINT_USAGE_RESTRICTION_VIOLATED", "TLS_CIPHER_RESTRICTION_VIOLATED", "MCP_SERVER_DISABLED",
    };

    // Nothing of the body but the codes is passed on.
    private static async Task<(string? Status, string? Reason)> ErrorAsync(HttpResponseMessage reply, CancellationToken ct)
    {
        try
        {
            var bytes = await PoliteFetcher.ReadAtMost(reply, MaxErrorBytes, ct).ConfigureAwait(false);
            return bytes is null ? (null, null) : ErrorCodes(bytes);
        }
        catch (Exception e) when (e is JsonException or IOException or HttpRequestException)
        {
            return (null, null);
        }
    }

    private static (string? Status, string? Reason) ErrorCodes(byte[] bytes)
    {
        using var document = JsonDocument.Parse(bytes);
        if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("error", out var e) || e.ValueKind != JsonValueKind.Object)
            return (null, null);
        var status = e.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String ? Code(s.GetString()) : null;
        var reason = e.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Array
            ? details.EnumerateArray().Where(d => d.ValueKind == JsonValueKind.Object
                    && d.TryGetProperty("@type", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == "type.googleapis.com/google.rpc.ErrorInfo"
                    && d.TryGetProperty("domain", out var dm) && dm.ValueKind == JsonValueKind.String && dm.GetString() == "googleapis.com"
                    && d.TryGetProperty("reason", out var r) && r.ValueKind == JsonValueKind.String)
                .Select(d => Code(d.GetProperty("reason").GetString())).FirstOrDefault()
            : null;
        return (status, reason);
    }
}
