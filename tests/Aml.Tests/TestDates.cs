namespace Aml.Tests;

internal static class TestDates
{
    /// <summary>The analysis date of a test whose expectations do not turn on the date.</summary>
    public static readonly DateOnly AsOf = new(2026, 12, 3);

    /// <summary>The bank's time zone the tests give CaseService (Analysis:TimeZone's default).</summary>
    public static readonly TimeZoneInfo Taipei = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
}
