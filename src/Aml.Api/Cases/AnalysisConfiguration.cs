namespace Aml.Api.Cases;

/// <summary>identity-adjudication.md#real-dates. An unknown zone stops the start, so another date is never silently in force.</summary>
internal static class AnalysisConfiguration
{
    public const string Key = "Analysis:TimeZone";
    private const string Default = "Asia/Taipei";

    public static TimeZoneInfo Read(IConfiguration configuration)
    {
        var id = configuration[Key] is { Length: > 0 } configured ? configured : Default;
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new InvalidOperationException(
                $"{Key}: time zone '{id}' was not found. Give an IANA id such as {Default}, and make sure the host carries the time-zone database (tzdata).", ex);
        }
    }
}
