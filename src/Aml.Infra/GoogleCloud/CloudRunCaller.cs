using System.Net.Http.Headers;

namespace Aml.Infra.GoogleCloud;

public static class CloudRunCaller
{
    public const string CheckedFirst = "X-Serverless-Authorization";

    private const string ServiceAccounts = ".iam.gserviceaccount.com";

    private const int LongestAddress = 254;

    public static string? Of(string authorization)
    {
        if (!AuthenticationHeaderValue.TryParse(authorization, out var header) || header is not { Parameter: { } jwt }) return null;
        if (!header.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            return GoogleToken.Email(jwt) is { } email && IsServiceAccount(email) ? email : null;
        }
        catch (GoogleApiException)
        {
            return null;
        }
    }

    public static bool IsServiceAccount(string email) =>
        email.Length <= LongestAddress && email.EndsWith(ServiceAccounts, StringComparison.Ordinal) && email.Count(c => c == '@') == 1
        && email.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '.' or '@');
}
