namespace Aml.Services.Cases;

internal static class BankDay
{
    public static DateOnly Today(this TimeProvider clock, TimeZoneInfo bank) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), bank).DateTime);
}
