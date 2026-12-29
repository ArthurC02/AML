using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Identifiers;

internal static partial class BirthDateAfterName
{
    private const int MaxAfter = 200, MaxBefore = 24;
    private const string JoinsNames = "、與及和跟同";
    private const string SameClause = @"[^。！？!?\n，,、；;]";
    private const string Unchecked = "待[查考]|(?:待|未|無[從法])" + SameClause + "{0,12}(?:查[明證]|考證|證實|確認|釐清|核[實對])";
    private const string Doubt = "(?:左右|上下|前後|(?:可能|疑似|恐)?不[詳明實]|尚?未確定|" + SameClause + "{0,12}(?:有[誤疑]|有?錯誤|存疑|" + Unchecked + @"))(?!\p{IsCJKUnifiedIdeographs})";
    private static readonly char[] Marks = [.. TextCharacters.CjkSentenceOrLineEnds, '，', ',', '、', '；', ';', '（', '(', '）', ')'];

    internal static Match Told(string text, int after) => RightAfter().Match(text, after);

    internal static bool IsTheNamesOwn(string text, int from, int after)
    {
        var rest = text.AsSpan(after, Math.Min(MaxAfter, text.Length - after));
        if (!rest.Contains('生') && !rest.Contains("年次", StringComparison.Ordinal)) return true;
        return FirstDate().Match(rest.ToString()) is not { Success: true } date
            || (IsClosed(rest[(date.Index + date.Length)..].ToString())
                && !FollowsAnotherName(RoleAtTheEnd.Replace(text[Math.Max(0, from - MaxBefore)..from], ""), rest.TrimStart(TextCharacters.InlineSpaces) is ['（' or '(', ..]));
    }

    private static bool IsClosed(string next)
    {
        if (ReturnsToTheDate().IsMatch(next)) return false;
        if (Ends().IsMatch(next)) return true;
        if (next.TrimStart(TextCharacters.InlineSpaces.ToCharArray()) is not ['，' or ',' or '、' or '；' or ';', .. var more]) return false;
        var item = (more.IndexOfAny(Marks) is >= 0 and var end ? more[..end] : more).Trim();
        return Biography().IsMatch(item) || IdentifierItem.Kind(item) is not (null or NewsIdentifierKind.BirthDate);
    }

    private static bool FollowsAnotherName(string before, bool bracket)
    {
        if (before.EndsWith('或') || before.EndsWith("還是", StringComparison.Ordinal)) return true;
        if (bracket) return false;
        if (before is not [.., '，' or ',']) return before.Length > 1 && JoinsNames.Contains(before[^1], StringComparison.Ordinal);
        var clause = before[(before.AsSpan(..^1).LastIndexOfAny(TextCharacters.CjkSentenceOrLineEnds + "，,、") + 1)..^1];
        var name = RoleAtTheStart.Replace(clause, "").Trim();
        return name.Length >= 2 && NameCandidates.TrimName(name)?.Length == name.Length;
    }

    private static readonly string Role = $"(?:(?:同案|另案)?(?:{string.Join('|', NewsRoles.Roles)}))?";
    private static readonly Regex RoleAtTheEnd = new($@"(?<!\s)\s*{Role}\s*$");
    private static readonly Regex RoleAtTheStart = new($@"^\s*{Role}");

    [GeneratedRegex(@"\G" + IdentifierItem.BornIn + "(?=[，,。；;）)]|$)")]
    private static partial Regex RightAfter();

    [GeneratedRegex(IdentifierItem.BornIn + @"|\d{2,4}\s?年(?:\s?\d{1,2}\s?月(?:\s?\d{1,2}\s?日)?)?\s?出?生|\d{2,3}\s?年次")]
    private static partial Regex FirstDate();

    [GeneratedRegex(@"^[^\S\n]*(?:$|[。！？!?]|\n(?!\s*[的之至或還])|[）)](?![\s，,、]*(?:[（(]|[亦抑]?或|還是|" + Doubt + ")))")]
    private static partial Regex Ends();

    [GeneratedRegex(@"^[^。！？!?\n]*(?:日期|生日|生年|年份|出生(?!地)|年[齡紀]|身[分份](?!證)|資料|資訊)")]
    private static partial Regex ReturnsToTheDate();

    [GeneratedRegex(@"^(?:\p{IsCJKUnifiedIdeographs}{2,12}人|\p{IsCJKUnifiedIdeographs}{1,5}族|\p{IsCJKUnifiedIdeographs}{0,14}(?:學歷|畢業|學位|文化)|(?:曾任|歷任|現任|原任|時任)[^或]{2,}|\d{4}年(?:\d{1,2}月)?(?:加入|參加|入黨)[^或]*|下稱.+)$")]
    private static partial Regex Biography();
}
