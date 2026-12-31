using System.Buffers;
using System.Text.RegularExpressions;

namespace Aml.Core.PublicTextReading.NamedPersons;

internal static partial class NewsNames
{
    internal static IEnumerable<string> OtherNames(string read, string written) => Places(read).Select(p => written.Substring(p.At, p.Length));

    internal static List<DocumentMention> Bylines(string text) => [.. Byline().Matches(text).Select(m => new DocumentMention(m.Index, m.Length))];

    [GeneratedRegex(@"記者\s?\p{IsCJKUnifiedIdeographs}{2,4}(?:[、\s]\p{IsCJKUnifiedIdeographs}{2,4}){0,3}\s?[／/]\p{IsCJKUnifiedIdeographs}{2,8}報[導道]|中央社記者\p{IsCJKUnifiedIdeographs}{4,8}\d{1,2}日電(?![話視影])")]
    private static partial Regex Byline();

    private static List<(int At, int Length)> Places(string text) =>
    [
        .. Names(text, RoleThenNamePattern),
        .. Names(text, ClauseOpeningName()),
        .. DottedName().Matches(text).Take(Mention.MaxMentions).Select(Dotted).Where(p => p.Length > 0),
        .. Pseudonym().Matches(text).Take(Mention.MaxMentions).Select(m => (m.Index, m.Groups["name"].Length)),
        .. LetteredParty().Matches(text).Take(Mention.MaxMentions).Select(m => (m.Index, m.Length)),
        .. Names(text, HeadingTitleThenNamePattern),
    ];

    private static IEnumerable<(int At, int Length)> Names(string text, Regex pattern) =>
        pattern.Matches(text).Take(Mention.MaxMentions)
            .Select(m => (At: m.Groups["name"].Index, NameCandidates.TrimName(NameCandidates.BeforeInCourt(text, m.Groups["name"]))?.Length))
            .Where(x => x.Length is { } length && !NameCandidates.HoldsOrganisation(text, x.At, length)).Select(x => (x.At, x.Length!.Value));

    private static (int At, int Length) Dotted(Match m)
    {
        var start = m.Groups["head"].ValueSpan.IndexOfAny(Transliteration);
        var stop = m.Groups["tail"].ValueSpan.IndexOfAny(NameCandidates.AfterNameChars);
        if (start < 0 || stop == 0) return default;
        return (m.Index + start, (stop > 0 ? m.Groups["tail"].Index + stop : m.Index + m.Length) - m.Index - start);
    }

    private static readonly SearchValues<char> Transliteration = SearchValues.Create(
        "阿埃艾安奧巴拜班貝本比彼波伯布查達戴德迪丁杜多厄恩法菲費芬弗福富格戈哈海漢赫亨胡華霍吉加傑金卡凱坎科克庫拉萊蘭朗勞雷黎里利莉林琳盧魯倫羅洛瑪馬麥曼梅門蒙米密摩莫穆納奈尼妮諾努帕佩皮普奇喬切瑞薩塞桑森沙莎史斯松蘇索塔泰坦特提湯托瓦威維韋溫沃西希謝休雅亞楊伊因英尤約澤扎茲翰頓絲歐蒂黛茵爾娜娃");

    private static readonly Regex RoleThenNamePattern = new($"(?:{string.Join('|', NewsRoles.Roles)})(?<name>\\p{{IsCJKUnifiedIdeographs}}{{2,4}})");

    private static readonly Regex HeadingTitleThenNamePattern = new(
        $"(?:{string.Join('|', NewsRoles.HeadingTitles.Select(t => string.Join(NewsRoles.HeadingSpace, t.AsEnumerable())))}){NewsRoles.HeadingSpace}"
        + @"(?<name>\p{IsCJKUnifiedIdeographs}{2,4}?)(?=律師|\s|$|[，,。、；（()）])");

    [GeneratedRegex(@"(?<=^|[，,。！？；\n、「」『』〕】]|而|但|則|另外|隨後|其後|後來|至於)(?<name>\p{IsCJKUnifiedIdeographs}{2,4}?)(?:也|亦|則|已|均)?(?=遭到|遭|被|獲|涉嫌|涉及|坦承|供稱|否認)", RegexOptions.Multiline)]
    private static partial Regex ClauseOpeningName();

    [GeneratedRegex(@"(?<head>\p{IsCJKUnifiedIdeographs}{1,4})(?<dot>[·．・‧•])(?<tail>\p{IsCJKUnifiedIdeographs}{1,6})")]
    private static partial Regex DottedName();

    [GeneratedRegex(@"(?<name>\p{IsCJKUnifiedIdeographs}{2,3})[（(]化名[）)]")]
    private static partial Regex Pseudonym();

    [GeneratedRegex(@"(?:少年|少女|男童|女童|被害人|告訴人|證人|被告|嫌犯)[A-ZＡ-Ｚ甲乙丙丁]")]
    private static partial Regex LetteredParty();
}
