using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.PartiesAndLists.Txt;

internal sealed partial class ProfileSections
{
    internal const string ProfileIdKey = "Profile_ID";
    internal const string DeceasedKey = "已故?";

    internal sealed record NotesLines(int FirstLine, List<string> Lines);

    private string? _section;
    private bool _inNotes;

    private Dictionary<string, string> Scalars { get; } = [];
    private Dictionary<string, List<string[]>> Tables { get; } = [];
    private NotesLines? Notes { get; set; }

    internal static (Dictionary<string, string> Scalars, Dictionary<string, List<string[]>> Tables, NotesLines? Notes) Read(string content)
    {
        var sections = new ProfileSections();
        var all = content.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < all.Length; i++) sections.ReadLine(all, i);
        return (sections.Scalars, sections.Tables, sections.Notes);
    }

    private void ReadLine(string[] all, int i)
    {
        var line = all[i];
        if (NotesStart().Match(line) is { Success: true } start)
        {
            (Notes ??= new NotesLines(i + 1, [])).Lines.Add(start.Groups[1].Value.Trim());
            (_inNotes, _section) = (true, null);
            return;
        }
        var m = KeyLine().Match(line);
        if (_inNotes && !(m.Success && EndsNotes(m, all.ElementAtOrDefault(i + 1))))
        {
            Notes!.Lines.Add(line.Trim());
            return;
        }
        _inNotes = false;
        if (m.Success) _section = ReadKey(m, Scalars, Tables);
        else if (_section is not null && line.Contains('\t', StringComparison.Ordinal)) Tables[_section].Add(Cells(line));
    }

    private static string? ReadKey(Match m, Dictionary<string, string> scalars, Dictionary<string, List<string[]>> tables)
    {
        var key = m.Groups[1].Value.Trim();
        var value = m.Groups[2].Value.Trim();
        if (key == ProfileIdKey && scalars.TryGetValue(key, out var first) && TextFolding.HalfWidthDigits(first) != TextFolding.HalfWidthDigits(value))
            throw new FormatException("A Profile file declares two Profile_IDs.");
        if (value.Length > 0)
        {
            scalars[key] = value;
            return null;
        }
        tables[key] = [];
        return key;
    }

    [GeneratedRegex("^\\s*(?:Watchlist\\s+)?ProfileNotes\\s*[:：](.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex NotesStart();

    private static readonly HashSet<string> KnownProfileKeys =
        [ProfileIdKey, "記錄類型", FieldLabels.Gender, DeceasedKey, "狀態", "關鍵字", "主要名稱", "拼寫變化", "國家資料", "日期", "職位", "地址", "身分證明", "其他識別碼", "名單資訊", "類別", "來源"];

    private static bool EndsNotes(Match key, string? next) =>
        KnownProfileKeys.Contains(key.Groups[1].Value.Trim())
        || (key.Groups[2].Value.Trim().Length == 0 && next?.Contains('\t', StringComparison.Ordinal) == true);

    [GeneratedRegex("^([^\\s:：]+\\??)[:：]\\s*(.*)$")]
    private static partial Regex KeyLine();
}
