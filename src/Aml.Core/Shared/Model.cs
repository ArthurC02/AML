using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Aml.Core.Shared;

public enum ValueState { Present, Missing, Ambiguous }

public enum DatePrecision { Year, Month, Day }

public enum Gender { Male, Female }

public sealed record FieldValue(string? Value, ValueState State, string? Detail = null);

/// <summary>
/// A date known to the year, the month or the day. It cannot be built with a month or a day that does not exist
/// (<see cref="ArgumentOutOfRangeException"/>); whether it is a real date (not a placeholder, not after the analysis
/// date) is <see cref="IsRealDate"/>.
/// </summary>
[method: JsonConstructor]
public readonly partial record struct PartialDate(int Year, int? Month = null, int? Day = null)
{
    private const string RocEraMarker = "民國";
    private const int RocYearOffset = 1911;
    private const int EarliestYear = 1800;
    private const int SentinelYear = 9999;
    private const int LastMonth = 12;

    // Placeholders systems write for an unknown date (the spreadsheet epochs 1899-12-30 and 1899-12-31, a default
    // 1900-01-01), also when written coarser (1900, 1900-01, 1899-12, 1899). 1970-01-01 is a real date: people are born on it.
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
        : throw new ArgumentOutOfRangeException(nameof(year), year, "年須為 1 至 9999");

    private static int? CheckedMonth(int? month) => month is null or (>= 1 and <= LastMonth) ? month
        : throw new ArgumentOutOfRangeException(nameof(month), month, "月須為 1 至 12");

    private static int? CheckedDay(int? day, int year, int? month) =>
        day is null || (year is >= 1 and <= SentinelYear && month is >= 1 and <= LastMonth && day >= 1 && day <= DateTime.DaysInMonth(year, month.Value)) ? day
        : throw new ArgumentOutOfRangeException(nameof(day), day, "日須是該月存在的一天");

    [property: Description("精度：YEAR、MONTH 或 DAY")]
    public DatePrecision Precision => Day is not null ? DatePrecision.Day : Month is not null ? DatePrecision.Month : DatePrecision.Year;

    /// <summary>
    /// A real date: a year from 1800 to 9998, a month and a day that exist, not a placeholder (1900-01-01, 1900-01, 1900, 1899,
    /// 1899-12-30, 1899-12-31, 1899-12; 0001-01-01 and 9999-12-31 by their years) and, given the analysis date, not after it (its
    /// first possible day is not later than <paramref name="asOf"/>). The one check every comparison of a date uses; a date
    /// that fails is missing. Without <paramref name="asOf"/> no future bound applies.
    /// </summary>
    public bool IsRealDate(DateOnly? asOf = null) =>
        Year is >= EarliestYear and < SentinelYear
        && Month is null or (>= 1 and <= LastMonth)
        && (Day is null || (Month is { } m && Day >= 1 && Day <= DateTime.DaysInMonth(Year, m)))
        && !IsSentinel
        && (asOf is not { } today || EarliestDay <= today);

    /// <summary>The earliest year a publication date (a received page's or a news file's) may have; an earlier one is taken as misread.</summary>
    public const int EarliestPublication = 1990;

    /// <summary>
    /// A real publication date: <see cref="IsRealDate"/> and not before <see cref="EarliestPublication"/>,
    /// the bound a received page's date has; an earlier one is taken as misread.
    /// </summary>
    public bool IsRealPublicationDate(DateOnly? asOf = null) => Year >= EarliestPublication && IsRealDate(asOf);

    /// <summary>
    /// Reads one date: 1973, 1972/4, 1990-07, 1992/4/10, 1980.05.20, 19800520, 1980年5月20日, 民國62年6月12日 (spaces
    /// allowed; 民國 needs 年, a month 月 and a day 日), 069/05/20 (a three-digit year with a leading zero, three parts with /,
    /// is a ROC year), 12 March 1950, March 12, 1950, and full-width forms. A 00 month or day lowers the precision only in
    /// the numeric form with - or / (1980-05-00, 1980/00/00); a 0 month or day in any other form is unparseable. A time may
    /// follow the date, nothing else. Null means UNPARSEABLE: no date, two different dates (the same date written twice is
    /// one), a remainder ((est.), ?, a label before the date, a number after 民國69年), a day that does not exist, ROC year 0,
    /// a two- or three-digit year without 民國 and without a leading zero (69/05/20, 105/05/20 are ambiguous), or a date that
    /// is not real (<see cref="IsRealDate"/> without the analysis date; a placeholder written with zeros, 1900-00-00, too).
    /// The wall clock is never read.
    /// </summary>
    public static PartialDate? Parse(string? s) => ParseAll(s) is [var one] ? one : null;

    /// <summary>
    /// Every distinct date a cell holds, as <see cref="Parse"/> reads each: dates separated by spaces, /, comma, semicolon
    /// or 、, each optionally followed by a time. Null when the cell is blank or anything in it is not such a date.
    /// </summary>
    public static IReadOnlyList<PartialDate>? ParseAll(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var text = HalfWidth(TextWidth.HalfWidthDigits(s)).Trim();
        var dates = new List<PartialDate>();
        var at = 0;
        while (true)
        {
            var m = OneDate().Match(text, at);
            if (!m.Success || Read(m) is not { } date) return null;
            if (!dates.Contains(date)) dates.Add(date);
            at = m.Index + m.Length;
            if (at == text.Length) return dates;
            var separator = DateSeparator().Match(text, at);
            if (separator.Success) at = separator.Index + separator.Length;
            else if (!char.IsWhiteSpace(text[at - 1])) return null;
        }
    }

    private static string HalfWidth(string s) =>
        string.Concat(s.Select(c => c is >= '\uFF01' and <= '\uFF5E' ? (char)(c - 0xFEE0) : c == '\u3000' ? ' ' : c));

    private static PartialDate? Read(Match m)
    {
        int? Number(string group) => m.Groups[group].Success ? int.Parse(m.Groups[group].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture) : null;
        var month = m.Groups["mon"].Success ? MonthOf(m.Groups["mon"].Value) : Number("m");
        if (month is null && m.Groups["mon"].Success) return null;
        int year;
        if (Number("roc") is { } roc)
        {
            if (roc == 0) return null;
            year = roc + RocYearOffset;
        }
        else year = Number("y")!.Value;
        var day = Number("d");
        if (year < EarliestYear || year >= SentinelYear) return null;
        // Only the numeric form with - or / writes an unknown month or day as 00 (1980-05-00, 1980/00/00).
        if ((month == 0 || day == 0) && !(m.Groups["s"].Value is "-" or "/" && PaddedOrNonZero(m.Groups["m"].Value) && PaddedOrNonZero(m.Groups["d"].Value)))
            return null;
        return FromParts(year, month, day) is { } real && real.IsRealDate() ? real : null;
    }

    private static readonly string[] MonthNames =
        ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];

    // A month's English name written whole (March, not Mar.); null for any other word.
    private static int? MonthOf(string word)
    {
        var i = Array.IndexOf(MonthNames, word.ToLowerInvariant());
        return i < 0 ? null : i + 1;
    }

    // A part written 00 or as a number other than zero; a single 0 is not the zero-padded unknown.
    private static bool PaddedOrNonZero(string part) => part is "00" || part.Any(c => c is not '0');

    private static PartialDate? FromParts(int year, int? month, int? day)
    {
        if (month == 0) return day is null or 0 ? new PartialDate(year) : null;
        if (month > LastMonth) return null;
        if (month is null) return day is null ? new PartialDate(year) : null;
        if (day is null or 0) return new PartialDate(year, month);
        return day <= DateTime.DaysInMonth(year, month.Value) ? new PartialDate(year, month, day) : null;
    }

    // One date at the position, then an optional time (T or a space, 上午/下午, hh:mm[:ss[.fff]], a zone or AM/PM) and spaces.
    // [0-9], not \d: \d also takes digits of other scripts, which int.Parse refuses.
    private const string RocDate = RocEraMarker + @"\s*(?<roc>[0-9]{1,3})\s*年(?:\s*(?<m>[0-9]{1,2})\s*月(?:\s*(?<d>[0-9]{1,2})\s*日)?)?";
    private const string WesternCjkDate = @"(?<y>[0-9]{4})\s*年(?:\s*(?<m>[0-9]{1,2})\s*月(?:\s*(?<d>[0-9]{1,2})\s*日)?)?";
    private const string NumericDate = @"(?<y>[0-9]{4})(?<s>[-/.])(?<m>[0-9]{1,2})(?:\k<s>(?<d>[0-9]{1,2}))?(?![0-9])";
    private const string LeadingZeroRocDate = @"(?<roc>0[0-9]{2})/(?<m>[0-9]{1,2})/(?<d>[0-9]{1,2})(?![0-9])";
    private const string CompactDate = @"(?<y>[0-9]{4})(?<m>[0-9]{2})(?<d>[0-9]{2})(?![0-9])";
    private const string YearOnly = @"(?<y>[0-9]{4})(?![0-9年])";
    private const string DayMonthYear = @"(?<d>[0-9]{1,2})\s+(?<mon>[A-Za-z]{3,9})\s+(?<y>[0-9]{4})(?![0-9])";
    private const string MonthDayYear = @"(?<mon>[A-Za-z]{3,9})\s+(?<d>[0-9]{1,2}),?\s+(?<y>[0-9]{4})(?![0-9])";
    private const string ClockTail = @":[0-5][0-9](?::[0-5][0-9](?:\.[0-9]+)?)?";
    private const string Clock12 = @"(?:0?[1-9]|1[0-2])" + ClockTail;
    private const string Clock24 = @"(?:[01]?[0-9]|2[0-3])" + ClockTail;
    private const string Zone = @"(?:\s*(?:Z|UTC|GMT|[+-](?:0[0-9]|1[0-3])(?::?[0-5][0-9])?|[+-]14(?::?00)?))?";
    private const string Time = @"(?:\s+(?:[上下]午\s*" + Clock12 + "|" + Clock12 + @"\s*[AaPp]\.?[Mm]\.?)|(?:T|\s+)" + Clock24 + Zone + ")?";

    [GeneratedRegex(@"\G(?:" + RocDate + "|" + WesternCjkDate + "|" + NumericDate + "|" + LeadingZeroRocDate + "|" + CompactDate + "|" + YearOnly + "|" + DayMonthYear
        + "|" + MonthDayYear + ")" + Time + @"\s*")]
    private static partial Regex OneDate();

    [GeneratedRegex(@"\G[/,;、|]\s*")]
    private static partial Regex DateSeparator();

    [property: Description("此日期可能代表的最晚一天")]
    public DateOnly LatestDay => new(Year, Month ?? LastMonth, Day ?? DateTime.DaysInMonth(Year, Month ?? LastMonth));

    public bool AgreesWith(PartialDate other) =>
        Year == other.Year
        && (Month is null || other.Month is null || Month == other.Month)
        && (Day is null || other.Day is null || Day == other.Day);

    /// <summary>Oldest the person born on this date can have been at a possibly imprecise time point.</summary>
    public int MaxAgeAt(PartialDate at)
    {
        var age = at.Year - Year;
        return BirthdaySurelyStillToCome(at) ? age - 1 : age;
    }

    /// <summary>Youngest the person born on this date can have been at a possibly imprecise time point.</summary>
    public int MinAgeAt(PartialDate at)
    {
        var age = at.Year - Year;
        return BirthdaySurelyCome(at) ? age : age - 1;
    }

    private bool BirthdaySurelyStillToCome(PartialDate at) =>
        at.Month < Month || (at.Month == Month && at.Day < Day);

    private bool BirthdaySurelyCome(PartialDate at) =>
        at.Month > Month || (at.Month == Month && at.Day >= Day);

    /// <summary>
    /// True only when every day this value can stand for is more than <paramref name="years"/> calendar years from every day
    /// <paramref name="other"/> can stand for: the later value's first possible day is after the earlier value's last possible
    /// day plus the years (29 February plus a common year is 28 February). An imprecise value is never further than it may be.
    /// </summary>
    public bool IsMoreThanYearsApart(PartialDate other, int years)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(years);
        bool LaterByMoreThan(DateOnly earlier, DateOnly later) =>
            years <= DateOnly.MaxValue.Year - earlier.Year && later > earlier.AddYears(years);
        return LaterByMoreThan(LatestDay, other.EarliestDay) || LaterByMoreThan(other.LatestDay, EarliestDay);
    }

    internal DateOnly EarliestDay => new(Year, Month ?? 1, Day ?? 1);

    public override string ToString() => Precision switch
    {
        DatePrecision.Year => Year.ToString(CultureInfo.InvariantCulture),
        DatePrecision.Month => string.Create(CultureInfo.InvariantCulture, $"{Year:D4}-{Month:D2}"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{Year:D4}-{Month:D2}-{Day:D2}"),
    };
}
