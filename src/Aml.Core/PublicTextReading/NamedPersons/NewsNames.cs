using System.Buffers;
using System.Text.RegularExpressions;

namespace Aml.Core.PublicTextReading.NamedPersons;

/// <summary>The names other than the Profile's a news text writes: after a role word, opening a clause, dotted, pseudonymous or lettered (watchlist-and-adverse-information.md#news-digest).</summary>
internal static partial class NewsNames
{
    internal static List<string> OtherNames(string text) =>
    [
        .. Names(text, RoleThenNamePattern),
        .. Names(text, ClauseOpeningName()),
        .. DottedName().Matches(text).Take(Mention.MaxMentions).Select(Dotted).OfType<string>(),
        .. Pseudonym().Matches(text).Take(Mention.MaxMentions).Select(m => m.Groups["name"].Value),
        .. LetteredParty().Matches(text).Take(Mention.MaxMentions).Select(m => m.Value),
        .. Names(text, HeadingTitleThenNamePattern),
    ];

    private static IEnumerable<string> Names(string text, Regex pattern) =>
        pattern.Matches(text).Take(Mention.MaxMentions)
            .Select(m => (Name: NameCandidates.TrimName(m.Groups["name"].Value), At: m.Groups["name"].Index))
            .Where(x => x.Name is not null && !NameCandidates.HoldsOrganisation(text, x.At, x.Name.Length)).Select(x => x.Name!);

    // 被告約翰·史密斯: the head kept from its first transliteration character.
    // ponytail: a seed set of transliteration characters (after Chen & Lee 1996, Busemann & Zhang 2008); tune on reporting.
    private static string? Dotted(Match m)
    {
        var head = m.Groups["head"].Value;
        var start = head.AsSpan().IndexOfAny(Transliteration);
        if (start < 0) return null;
        var tail = m.Groups["tail"].Value;
        var stop = tail.AsSpan().IndexOfAny(NameCandidates.AfterNameChars);
        if (stop == 0) return null;
        return head[start..] + m.Groups["dot"].Value + (stop > 0 ? tail[..stop] : tail);
    }

    private static readonly SearchValues<char> Transliteration = SearchValues.Create(
        "阿埃艾安奧巴拜班貝本比彼波伯布查達戴德迪丁杜多厄恩法菲費芬弗福富格戈哈海漢赫亨胡華霍吉加傑金卡凱坎科克庫拉萊蘭朗勞雷黎里利莉林琳盧魯倫羅洛瑪馬麥曼梅門蒙米密摩莫穆納奈尼妮諾努帕佩皮普奇喬切瑞薩塞桑森沙莎史斯松蘇索塔泰坦特提湯托瓦威維韋溫沃西希謝休雅亞楊伊因英尤約澤扎茲翰頓絲歐蒂黛茵爾娜娃");

    private static readonly Regex RoleThenNamePattern = new($"(?:{string.Join('|', NewsRoles.Roles)})(?<name>\\p{{IsCJKUnifiedIdeographs}}{{2,4}})");

    // A judgment's heading and signature lines (法　官　王大明, 選任辯護人　李四律師): the name must end there, since prose spaces no title.
    private static readonly Regex HeadingTitleThenNamePattern = new(
        $"(?:{string.Join('|', NewsRoles.HeadingTitles.Select(t => string.Join(NewsRoles.HeadingSpace, t.AsEnumerable())))}){NewsRoles.HeadingSpace}"
        + @"(?<name>\p{IsCJKUnifiedIdeographs}{2,4}?)(?=律師|\s|$|[，,。、；（()）])");

    // A dateline's closing bracket (〔記者／臺北報導〕, 【記者／台北報導】) opens the lead's first clause.
    [GeneratedRegex(@"(?<=^|[，,。！？；\n、「」『』〕】]|而|但|則|另外|隨後|其後|後來|至於)(?<name>\p{IsCJKUnifiedIdeographs}{2,4}?)(?:也|亦|則|已|均)?(?=遭到|遭|被|獲|涉嫌|涉及|坦承|供稱|否認)", RegexOptions.Multiline)]
    private static partial Regex ClauseOpeningName();

    [GeneratedRegex(@"(?<head>\p{IsCJKUnifiedIdeographs}{1,4})(?<dot>[·．・‧•])(?<tail>\p{IsCJKUnifiedIdeographs}{1,6})")]
    private static partial Regex DottedName();

    [GeneratedRegex(@"(?<name>\p{IsCJKUnifiedIdeographs}{2,3})[（(]化名[）)]")]
    private static partial Regex Pseudonym();

    [GeneratedRegex(@"(?:少年|少女|男童|女童|被害人|告訴人|證人|被告|嫌犯)[A-ZＡ-Ｚ甲乙丙丁]")]
    private static partial Regex LetteredParty();
}
