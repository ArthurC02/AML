namespace Aml.Api;

/// <summary>
/// The bank's time zone the analysis date is taken in (docs/feature/identity-adjudication.md#real-dates): Analysis:TimeZone,
/// an IANA id, Asia/Taipei when absent. Resolved once at the start; an id the system does not know, or a host without a
/// time-zone database, stops the start, so a mistyped zone never leaves another date silently in force.
/// </summary>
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
