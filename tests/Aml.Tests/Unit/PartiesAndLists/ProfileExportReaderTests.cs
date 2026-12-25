using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Infra.PartiesAndLists.Txt;

namespace Aml.Tests.Unit.PartiesAndLists;

/// <summary>A list Profile read by ProfileExportReader: the dates read and the date findings, and the notes cap.</summary>
[Unit(typeof(ProfileExportReader))]
public class ProfileExportReaderTests
{
    // A Profile's 日期 table, one row per cell ("|" between rows), of an invented person.
    private static readonly string[] ProfileHead = ["Profile_ID:\t1", "記錄類型:\tPerson", "主要名稱:", "編號\t名字\t姓", "1\tWen-hua\tChang", "日期:", "編號\t類型\t日期"];

    private static SourceProfile ProfileWithDates(string kind, string cells) =>
        ProfileExportReader.ParseProfile(string.Concat(ProfileHead
            .Concat(cells.Split('|').Select((cell, i) => $"{i + 1}\t{kind}\t{cell}")).Select(l => l + "\n")));

    // The Profile read from an invented TXT export, the notes after "Watchlist ProfileNotes: ".
    private static SourceProfile TxtProfile(string notes) => ProfileExportReader.ParseProfile(string.Join('\n',
        "Profile_ID:\t1", "記錄類型:\tPerson", "性別:\tMale", "已故?:\tFalse", "狀態:\tActive",
        "主要名稱:", "編號\t名字\t姓", "1\tWen-hua\tChang", "OSN\t張文華",
        "國家資料:", "編號\t類型\t國家", "1\tCitizenship\tTaiwan",
        "類別:", "編號\t描述1\t描述2", "1\tSpecial Interest Person (SIP)\tFraud",
        $"Watchlist ProfileNotes: {notes}") + "\n");

    [Fact]
    public void Blank_lines_and_padding_do_not_count_against_the_notes_cap()
    {
        // 30,000 characters of text and about 10,000 of padding inside the lines (spaces, tabs, ideographic spaces) and blank
        // lines: the stored notes hold the text, uncut.
        var half = string.Concat(Enumerable.Repeat("Sample text. ", 11)) + "Sample";
        var line = half + new string(' ', 33) + new string('\t', 33) + new string('　', 33) + half;
        var padded = string.Join("\n\n", Enumerable.Repeat(line, 101));
        Assert.InRange(padded.Length, 40_000, 41_000);
        var p = TxtProfile("Profile: " + padded);
        Assert.DoesNotContain(Findings.NotesTruncated, p.Findings);
        Assert.DoesNotContain("  ", p.Notes!.Raw, StringComparison.Ordinal);
        // 40,000 characters of text are still cut.
        Assert.Contains(Findings.NotesTruncated, TxtProfile("Profile: " + string.Concat(Enumerable.Repeat("Sample text. ", 3077))).Findings);
    }

    // A Profile birth or death date cell: the dates read and the date findings. Two dates in a cell are two values; any other
    // remainder, a sentinel date or ROC year 0 is unparseable; a blank or placeholder cell is missing with its finding; dates
    // of death that differ leave none, AMBIGUOUS.
    [Theory]
    [InlineData("Date of Birth", "1980-05-20", "1980-05-20", "")]
    [InlineData("Date of Birth", "1950-01-01 1980-05-20", "1950-01-01,1980-05-20", "PROFILE_MULTIPLE_DOB")]
    [InlineData("Date of Birth", "1980/05/20 / 1950/01/01", "1980-05-20,1950-01-01", "PROFILE_MULTIPLE_DOB")]
    [InlineData("Date of Birth", "1950-01-01 (est.)", "", "UNPARSEABLE:Date of Birth")]
    [InlineData("Date of Birth", "1950-01-01 ?", "", "UNPARSEABLE:Date of Birth")]
    [InlineData("Date of Birth", "1900-01-01", "", "UNPARSEABLE:Date of Birth")]
    [InlineData("Date of Birth", "1900-00-00", "", "UNPARSEABLE:Date of Birth")]
    [InlineData("Date of Birth", "1970-01-01", "1970-01-01", "")]   // a real date
    [InlineData("Date of Birth", "1899-12-00", "", "UNPARSEABLE:Date of Birth")]
    [InlineData("Date of Birth", "1980-05-20 1980-05-20", "1980-05-20", "")]   // the same date twice is one date
    [InlineData("Date of Birth", "民國0年1月1日", "", "UNPARSEABLE:Date of Birth")]
    [InlineData("Date of Birth", "民國 69 年 5 月 20 日", "1980-05-20", "")]
    [InlineData("Date of Birth", "2026-12-31", "2026-12-31", "")]   // the analysis date bounds it in identity
    [InlineData("Date of Death", "1990-01-01", "1990-01-01", "")]
    [InlineData("Date of Death", "1990-01-01|1990-01-01", "1990-01-01", "")]
    [InlineData("Date of Death", "1990-01-01|1995-03-04", "", "AMBIGUOUS:Date of Death")]
    [InlineData("Date of Death", "1990-01-01 1995-03-04", "", "AMBIGUOUS:Date of Death")]
    [InlineData("Date of Death", "1900-01-01", "", "UNPARSEABLE:Date of Death")]
    [InlineData("Date of Death", "1990-01-01|1899-12-30", "1990-01-01", "UNPARSEABLE:Date of Death")]
    [InlineData("Date of Birth", "", "", "FIELD_BLANK:Date of Birth")]
    [InlineData("Date of Birth", "-", "", "PLACEHOLDER_DASH:Date of Birth")]
    [InlineData("Date of Birth", "未提供", "", "PLACEHOLDER_TEXT:Date of Birth")]
    [InlineData("Date of Birth", "N/A", "", "PLACEHOLDER_TEXT:Date of Birth")]
    [InlineData("Date of Birth", "1980-05-20|-", "1980-05-20", "PLACEHOLDER_DASH:Date of Birth")]
    [InlineData("Date of Death", "1990-01-01|未提供", "1990-01-01", "PLACEHOLDER_TEXT:Date of Death")]
    [InlineData("Date of Birth", "1980-05-20|1980-05-20", "1980-05-20", "")]   // two rows of one date are one date
    public void A_profile_date_cell_reads_as_its_dates(string kind, string cells, string dates, string findings)
    {
        var p = ProfileWithDates(kind, cells);
        var read = kind == "Date of Birth" ? p.DatesOfBirth : p.DateOfDeath is { } death ? [death] : [];
        Assert.Equal((dates, findings), (string.Join(",", read), string.Join(",", p.Findings.Where(f => f.Contains("Date of", StringComparison.Ordinal) || f == Findings.ProfileMultipleDob))));
    }

    [Theory]
    [InlineData("甲機關\t甲名單\tActive\t2025/11/01\t-", null, "")]
    [InlineData("甲機關\t甲名單\tActive\t2025/11/01\t-|乙機關\t乙名單\tDelisted\t2025/11/01\t-", "乙名單", "")]
    [InlineData("乙機關\t乙名單|甲機關\t甲名單\tActive\t2025/11/01\t-", null, "UNPARSEABLE:名單資訊")]
    public void Every_readable_official_list_row_is_an_entry(string rows, string? further, string findings)
    {
        var p = ProfileExportReader.ParseProfile(string.Concat(ProfileHead.Concat(["名單資訊:", "機關\t名單\t狀態\t決定日期\t罪名", .. rows.Split('|')]).Select(l => l + "\n")));
        Assert.Equal(new OfficialListEntry("甲機關", "甲名單", "Active", null), p.OfficialList);
        Assert.Equal(further, p.FurtherOfficialLists?.Single().List);
        Assert.Equal(findings, string.Join(",", p.Findings.Where(f => f.Contains("名單資訊", StringComparison.Ordinal))));
    }

    // A row is numbered only by digits, half or full width; a sign is no row number.
    [Theory]
    [InlineData("1", "1980-05-20")]
    [InlineData("１", "1980-05-20")]
    [InlineData("+1", "")]
    [InlineData("-1", "")]
    public void Only_a_row_numbered_by_digits_is_a_table_row(string number, string dates)
    {
        var p = ProfileExportReader.ParseProfile(string.Concat(ProfileHead.Append($"{number}\tDate of Birth\t1980-05-20").Select(l => l + "\n")));
        Assert.Equal(dates, string.Join(",", p.DatesOfBirth));
    }
}
