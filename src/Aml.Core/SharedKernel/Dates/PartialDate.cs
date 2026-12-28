using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Dates;

public readonly partial record struct PartialDate(int Year, int? Month = null, int? Day = null)
{
    internal const string RocEraMarker = "民國";
    private const int RocYearOffset = 1911;
    public const int FirstGregorianYear = 1000;
    public const int EarliestPublication = 1990;
    private const int EarliestYear = 1800;
    private const int SentinelYear = 9999;
    private const int LastMonth = 12;

    private const string RocDate = RocEraMarker + @"\s*(?<roc>[0-9]{1,3})\s*年(?:\s*(?<m>[0-9]{1,2})\s*月(?:\s*(?<d>[0-9]{1,2})\s*日)?)?";
    private const string WesternCjkDate = @"(?<y>[0-9]{4})\s*年(?:\s*(?<m>[0-9]{1,2})\s*月(?:\s*(?<d>[0-9]{1,2})\s*日)?)?";
    private const string NumericDate = @"(?<y>[0-9]{4})(?<s>[-/.])(?<m>[0-9]{1,2})(?:\k<s>(?<d>[0-9]{1,2}))?(?![0-9])";
    private const string LeadingZeroRocDate = @"(?<roc>0[0-9]{2})/(?<m>[0-9]{1,2})/(?<d>[0-9]{1,2})(?![0-9])";
    private const string CompactDate = @"(?<y>[0-9]{4})(?<m>[0-9]{2})(?<d>[0-9]{2})(?![0-9])";
    private const string YearOnly = @"(?<y>[0-9]{4})(?![0-9年])";
    private const string DayMonthYear = @"(?<d>[0-9]{1,2})(?:\s+|[-/])(?<mon>[A-Za-z]{3,9}\.?)(?:\s+|[-/])(?<y>[0-9]{4})(?![0-9])";
    private const string MonthDayYear = @"(?<mon>[A-Za-z]{3,9}\.?)\s+(?<d>[0-9]{1,2}),?\s+(?<y>[0-9]{4})(?![0-9])";
    private const string MonthYear = @"(?<mon>[A-Za-z]{3,9}\.?)(?:\s+|[-/])(?<y>[0-9]{4})(?![0-9])";
    private const string ClockTail = @":[0-5][0-9](?::[0-5][0-9](?:\.[0-9]+)?)?";
    private const string Clock12 = @"(?:0?[1-9]|1[0-2])" + ClockTail;
    private const string Clock24 = @"(?:[01]?[0-9]|2[0-3])" + ClockTail;
    private const string Zone = @"(?:\s*(?:Z|UTC|GMT|[+-](?:0[0-9]|1[0-3])(?::?[0-5][0-9])?|[+-]14(?::?00)?))?";
    private const string Time = @"(?:\s+(?:[上下]午\s*" + Clock12 + "|" + Clock12 + @"\s*[AaPp]\.?[Mm]\.?)|(?:T|\s+)" + Clock24 + Zone + ")?";

    private static readonly string[] MonthNames =
        ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];

    private bool IsSentinel =>
        (Year == 1900 && Month is null or 1 && Day is null or 1)
        || (Year == 1899 && (Month is null || (Month == LastMonth && Day is null or 30 or 31)));

    [Description("年")]
    public int Year
    {
        get;
        init
        {
            var year = CheckedYear(value);
            CheckedDay(Day, value, Month);
            field = year;
        }
    } = CheckedYear(Year);

    [Description("月；只知道年時為 null")]
    public int? Month { get; } = CheckedMonth(Month);

    [Description("日；只知道年或年月時為 null")]
    public int? Day { get; } = CheckedDay(Day, Year, Month);

    private static int CheckedYear(int year) => year is >= 1 and <= SentinelYear ? year
        : throw new ArgumentOutOfRangeException(nameof(year), year, PartialDateWords.YearOutOfRange);

    private static int? CheckedMonth(int? month) => month is null or (>= 1 and <= LastMonth) ? month
        : throw new ArgumentOutOfRangeException(nameof(month), month, PartialDateWords.MonthOutOfRange);

    private static int? CheckedDay(int? day, int year, int? month) =>
        day is null || (year is >= 1 and <= SentinelYear && month is >= 1 and <= LastMonth && day >= 1 && day <= DateTime.DaysInMonth(year, month.Value)) ? day
        : throw new ArgumentOutOfRangeException(nameof(day), day, PartialDateWords.DayNotInMonth);

    [property: Description("精度：YEAR、MONTH 或 DAY")]
    public DatePrecision Precision
    {
        get
        {
            if (Day is not null) return DatePrecision.Day;
            return Month is not null ? DatePrecision.Month : DatePrecision.Year;
        }
    }

    public bool IsRealDate(DateOnly? asOf = null) =>
        Year is >= EarliestYear and < SentinelYear
        && !IsSentinel
        && (asOf is not { } today || EarliestDay <= today);

    public bool IsRealPublicationDate(DateOnly? asOf = null) => Year >= EarliestPublication && IsRealDate(asOf);

    public static PartialDate? Parse(string? s) => ParseAll(s) is [var one] ? one : null;

    public static IReadOnlyList<PartialDate>? ParseAll(string? s)
    {
        var text = TextFolding.HalfWidthAsciiAndSpace(s ?? "").Trim();
        var dates = new List<PartialDate>();
        var at = 0;
        while (at >= 0 && at < text.Length) at = ReadDate(text, at, dates);
        return at > 0 ? dates : null;
    }

    private static int ReadDate(string text, int at, List<PartialDate> dates)
    {
        var m = OneDate().Match(text, at);
        var end = m.Index + m.Length;
        if (!m.Success || Read(m) is not { } date) return -1;
        if (!dates.Contains(date)) dates.Add(date);
        return end == text.Length ? end : NextDateStart(text, end);
    }

    private static int NextDateStart(string text, int at)
    {
        var separator = DateSeparator().Match(text, at);
        if (!separator.Success) return char.IsWhiteSpace(text[at - 1]) ? at : -1;
        var next = separator.Index + separator.Length;
        return next == text.Length ? -1 : next;
    }

    private static PartialDate? Read(Match m)
    {
        var named = m.Groups["mon"].Success;
        var month = named ? MonthOf(m.Groups["mon"].Value) : Number(m, "m");
        var day = Number(m, "d");
        if (named && month is null || (month == 0 || day == 0) && !IsPaddedNumericDate(m)) return null;
        return YearOf(m) is { } year and >= EarliestYear and < SentinelYear && FromParts(year, month, day) is { } date && date.IsRealDate() ? date : null;
    }

    private static int? Number(Match m, string group) =>
        m.Groups[group].Success ? int.Parse(m.Groups[group].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture) : null;

    private static int? YearOf(Match m) => Number(m, "roc") switch
    {
        0 => null,
        { } roc => roc + RocYearOffset,
        null => Number(m, "y"),
    };

    private static int? MonthOf(string word)
    {
        var name = word.ToLowerInvariant();
        var shortened = name.TrimEnd('.');
        var i = Array.FindIndex(MonthNames, m => m == name || m[..3] == shortened || (shortened == "sept" && m == "september"));
        return i < 0 ? null : i + 1;
    }

    private static bool IsPaddedNumericDate(Match m) =>
        m.Groups["s"].Value is "-" or "/" && PaddedOrNonZero(m.Groups["m"].Value) && PaddedOrNonZero(m.Groups["d"].Value);

    private static bool PaddedOrNonZero(string part) => part is "00" || part.Any(c => c is not '0');

    private static PartialDate? FromParts(int year, int? month, int? day)
    {
        if (month == 0) return day is null or 0 ? new PartialDate(year) : null;
        if (month > LastMonth) return null;
        if (month is null) return day is null ? new PartialDate(year) : null;
        if (day is null or 0) return new PartialDate(year, month);
        return day <= DateTime.DaysInMonth(year, month.Value) ? new PartialDate(year, month, day) : null;
    }

    [GeneratedRegex(@"\G(?:" + RocDate + "|" + WesternCjkDate + "|" + NumericDate + "|" + LeadingZeroRocDate + "|" + CompactDate + "|" + YearOnly + "|" + DayMonthYear
        + "|" + MonthDayYear + "|" + MonthYear + ")" + Time + @"\s*")]
    private static partial Regex OneDate();

    [GeneratedRegex(@"\G[/,;、|]\s*")]
    private static partial Regex DateSeparator();

    [property: Description("此日期可能代表的最晚一天")]
    public DateOnly LatestDay => new(Year, Month ?? LastMonth, Day ?? DateTime.DaysInMonth(Year, Month ?? LastMonth));

    internal DateOnly EarliestDay => new(Year, Month ?? 1, Day ?? 1);

    public bool AgreesWith(PartialDate other) =>
        Year == other.Year
        && (Month is null || other.Month is null || Month == other.Month)
        && (Day is null || other.Day is null || Day == other.Day);

    public bool IsBefore(PartialDate other)
    {
        if (Year != other.Year) return Year < other.Year;
        return Month != other.Month ? Month < other.Month : Day < other.Day;
    }

    public int MaxAgeAt(PartialDate at) => at.Year - Year - (BirthdaySurelyStillToCome(at) ? 1 : 0);

    public int MinAgeAt(PartialDate at) => at.Year - Year - (BirthdaySurelyCome(at) ? 0 : 1);

    private bool BirthdaySurelyStillToCome(PartialDate at) =>
        at.Month < Month || (at.Month == Month && at.Day < Day);

    private bool BirthdaySurelyCome(PartialDate at) =>
        at.Month > Month || (at.Month == Month && at.Day >= Day);

    public bool IsMoreThanYearsApart(PartialDate other, int years)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(years);
        bool LaterByMoreThan(DateOnly earlier, DateOnly later) =>
            years <= DateOnly.MaxValue.Year - earlier.Year && later > earlier.AddYears(years);
        return LaterByMoreThan(LatestDay, other.EarliestDay) || LaterByMoreThan(other.LatestDay, EarliestDay);
    }

    public override string ToString() => Precision switch
    {
        DatePrecision.Year => Year.ToString(CultureInfo.InvariantCulture),
        DatePrecision.Month => string.Create(CultureInfo.InvariantCulture, $"{Year:D4}-{Month:D2}"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{Year:D4}-{Month:D2}-{Day:D2}"),
    };
}
