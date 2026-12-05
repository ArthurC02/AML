using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.Normalization;
using Aml.Core.Screening.Stage;

namespace Aml.Core.PublicText;

public static partial class NewsDigests
{
    // ---- People ------------------------------------------------------------------------------------------------

    // Who the news names: the Profile's own names; a name right after a role (被告王大明, 董事長李四); a 2 to 4 character
    // name of a common or compound surname opening a clause before 遭, 被, 涉嫌 …; a dotted foreign or indigenous name
    // (約翰·史密斯); a name marked 化名; a lettered party (少年A); and the anonymised forms 王姓男子, 王男, 王嫌, 王董.
    // Every other occurrence of a name found so is a mention too.
    private static List<Mention> Mentions(string text, List<string> names, HashSet<string> surnames)
    {
        var found = new List<Mention>();
        var shown = names.FirstOrDefault(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));
        foreach (var name in names.OrderByDescending(n => n.Length))
            AddAll(found, text, name, ProfileKey, shown ?? name, NewsMatch.ProfileName);

        var others = new List<string>();
        foreach (var pattern in new[] { RoleThenName(), ClauseOpeningName() })
            foreach (Match m in pattern.Matches(text).Take(MaxMentions))
                if (TrimName(m.Groups["name"].Value) is { } name && !HoldsOrganisation(text, m.Groups["name"].Index, name.Length)) others.Add(name);
        foreach (Match m in DottedName().Matches(text).Take(MaxMentions))
            if (Dotted(m) is { } name) others.Add(name);
        foreach (Match m in Pseudonym().Matches(text).Take(MaxMentions)) others.Add(m.Groups["name"].Value);
        foreach (Match m in LetteredParty().Matches(text).Take(MaxMentions)) others.Add(m.Value);
        foreach (var name in others.Distinct(StringComparer.Ordinal).Take(MaxPeople))
        {
            // Only the Profile's own name is theirs: 王明 is not 王明華.
            var profile = names.Contains(name, StringComparer.OrdinalIgnoreCase);
            AddAll(found, text, name, profile ? ProfileKey : name, profile ? shown ?? name : name, profile ? NewsMatch.ProfileName : NewsMatch.OtherPerson);
        }

        foreach (Match m in Anonymised().Matches(text))
        {
            if (found.Count >= MaxFound) break;
            var surname = m.Groups["surname"].Value;
            if (surname.Length == 1 && !StageGlossary.CommonSurnames.Contains(surname[0], StringComparison.Ordinal)) continue;
            if (!m.Groups["named"].Success && !StandsAlone(text, m)) continue;
            found.Add(new(m.Index, m.Length, "~" + surname, m.Value, surnames.Contains(surname) ? NewsMatch.ProfileSurname : NewsMatch.OtherPerson,
                AnonymousRole(m.Groups["kind"].Value), Anonymous: true));
        }

        // One mention per place, the longest; then the role written just before it.
        var kept = new List<Mention>();
        var end = 0;
        foreach (var m in found.OrderBy(m => m.At).ThenByDescending(m => m.Length))
        {
            if (m.At < end) continue;
            kept.Add(m with { Role = m.Role ?? RoleBefore(text, m.At) });
            end = m.At + m.Length;
            if (kept.Count == MaxMentions) break;
        }
        return LinkAliases(kept);
    }

    // 王男, 王嫌, 王董 are the person named in full with that surname, when exactly one is; with two or more (王大明 and
    // 王小華) they stay apart, as Taiwanese reporting itself splits them.
    private static List<Mention> LinkAliases(List<Mention> kept)
    {
        var fullBySurname = kept.Where(m => !m.Anonymous && CjkText.IsCjk(m.Name[0]) && !m.Name.AsSpan().ContainsAny(Dots))
            .GroupBy(m => Surname(m.Name), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.DistinctBy(m => m.Key, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        return kept.Select(m => m.Anonymous && fullBySurname.TryGetValue(m.Key[1..], out var full) && full.Count == 1
            ? m with { Key = full[0].Key, Match = full[0].Match }
            : m).ToList();
    }

    // Each name at most MaxPerName times, so one name cannot crowd out the others. A 2 character name followed by a
    // character that does not follow a name is part of a longer one (王明 in 王明華) and is not a mention.
    private static void AddAll(List<Mention> found, string text, string name, string key, string shown, NewsMatch match)
    {
        var added = 0;
        for (var at = text.IndexOf(name, StringComparison.OrdinalIgnoreCase); at >= 0 && added < MaxPerName;
             at = text.IndexOf(name, at + name.Length, StringComparison.OrdinalIgnoreCase))
        {
            var next = at + name.Length;
            if (name.Length == 2 && next < text.Length && CjkText.IsCjk(text[next]) && !AfterName.Contains(text[next], StringComparison.Ordinal)
                && !Roles.Any(r => text.AsSpan(next).StartsWith(r, StringComparison.Ordinal))) continue;
            found.Add(new(at, name.Length, key, shown, match, null));
            added++;
        }
    }

    // A compound surname (張簡, 歐陽 …) takes two characters, any other one; ponytail: the compound list is the ones seen
    // in Taiwan (內政部 statistics) plus the classical ones.
    internal static string Surname(string name) =>
        name.Length >= 3 && CompoundSurnames.Contains(name[..2]) ? name[..2] : name[..1];

    // The surname of a name, already known to be a person's, written as an anonymised form (王男, 王嫌, 王姓被告, 歐陽姓男子)
    // or as the surname alone (王姓), else null. Any character may be the surname here: the common-surname check above keeps
    // words out of the text's names, which the caller has already done.
    internal static string? AnonymisedSurname(string name) =>
        Anonymised().Match(name) is { Success: true, Index: 0 } m && m.Length == name.Length ? m.Groups["surname"].Value
        : name.Length >= 2 && name[^1] == '姓' && (name.Length == 2 || CompoundSurnames.Contains(name[..^1])) ? name[..^1] : null;

    private static readonly HashSet<string> CompoundSurnames = new(
        ["張簡", "歐陽", "范姜", "周黃", "江謝", "張廖", "司馬", "諸葛", "上官", "司徒", "東方", "夏侯", "皇甫", "公孫", "令狐", "慕容"], StringComparer.Ordinal);

    // 被告王明涉嫌 reads 王明涉 as a name: a last character that usually follows a name ends it a character earlier. The
    // surname must be common or compound, the given name's first character not one that makes a word of it (許多, 王男,
    // 高層), and a two character given name not end in an organisation's character (林務局).
    // ponytail: fixed character lists; a name ending in one of them (陳志於) is cut, one ending in an organisation
    // character (林志局) is dropped.
    private static string? TrimName(string candidate)
    {
        var compound = candidate.Length >= 3 && CompoundSurnames.Contains(candidate[..2]);
        int min = compound ? 3 : 2, max = compound ? 4 : 3;
        var name = candidate.Length > max ? candidate[..max] : candidate;
        if (name.Length > min && AfterName.Contains(name[^1], StringComparison.Ordinal)) name = name[..^1];
        if (name.Length < min) return null;
        var given = name[(compound ? 2 : 1)..];
        if (!compound && !StageGlossary.CommonSurnames.Contains(name[0], StringComparison.Ordinal)) return null;
        if (NotGivenName.Contains(given[0], StringComparison.Ordinal)) return null;
        return given.Length == 2 && Organisation.Contains(given[1], StringComparison.Ordinal) ? null : name;
    }

    // 林口分局, 王品集團, 國泰銀行: an organisation's name word starts inside the candidate or right after it; 金融帳戶,
    // 田產, 金條: an asset word starts anywhere in it.
    private static bool HoldsOrganisation(string text, int at, int length)
    {
        for (var k = 0; k <= length && at + k < text.Length; k++)
        {
            var rest = text.AsSpan(at + k);
            if (k > 0)
                foreach (var suffix in OrganisationWords)
                    if (rest.StartsWith(suffix, StringComparison.Ordinal)) return true;
            if (k < length)
                foreach (var asset in AssetWords)
                    if (rest.StartsWith(asset, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static readonly string[] AssetWords =
        ["帳戶", "帳號", "金融", "資產", "財產", "田產", "房產", "地產", "金條", "金飾", "存款", "股票", "股份", "車輛", "名下"];

    private static readonly string[] OrganisationWords =
    [
        "公司", "集團", "控股", "企業", "實業", "銀行", "商銀", "證券", "投信", "投顧", "壽險", "產險", "基金會", "協會", "公會", "農會",
        "地檢", "法院", "地院", "分局", "派出所", "大學", "醫院", "國小", "國中", "高中", "宮", "廟", "寺",
    ];

    // ponytail: a real name ending in one of these (林志和, 陳建一) is cut a character short; tune on reporting.
    internal const string AfterName = "涉遭被於在與和及等因已則也亦向將稱表說為以今昨日前後是並經對到把從坦供否辯指曾仍再又均都一的獲未不有無";
    private const string NotGivenName = "多姓男女嫌翁婦某家氏方達等們層務官司局會署院校部處所隊組系廠業界商";
    private const string Organisation = "局會司署院校部處所隊組廠行社團";

    // 約翰·史密斯, 瓦歷斯·諾幹: a dotted name. The part before the dot drops what precedes the name (被告約翰 → 約翰) by
    // keeping it from the first transliteration character; the part after ends where a name usually ends (遭, 涉, 說 …).
    // ponytail: a seed set of transliteration characters (after Chen & Lee 1996, Busemann & Zhang 2008); tune on reporting.
    private static string? Dotted(Match m)
    {
        var head = m.Groups["head"].Value;
        var start = head.AsSpan().IndexOfAny(Transliteration);
        if (start < 0) return null;
        var tail = m.Groups["tail"].Value;
        var stop = tail.AsSpan().IndexOfAny(AfterNameChars);
        if (stop == 0) return null;
        return head[start..] + m.Groups["dot"].Value + (stop > 0 ? tail[..stop] : tail);
    }

    private static readonly SearchValues<char> Transliteration = SearchValues.Create(
        "阿埃艾安奧巴拜班貝本比彼波伯布查達戴德迪丁杜多厄恩法菲費芬弗福富格戈哈海漢赫亨胡華霍吉加傑金卡凱坎科克庫拉萊蘭朗勞雷黎里利莉林琳盧魯倫羅洛瑪馬麥曼梅門蒙米密摩莫穆納奈尼妮諾努帕佩皮普奇喬切瑞薩塞桑森沙莎史斯松蘇索塔泰坦特提湯托瓦威維韋溫沃西希謝休雅亞楊伊因英尤約澤扎茲翰頓絲歐蒂黛茵爾娜娃");

    private static readonly SearchValues<char> AfterNameChars = SearchValues.Create(AfterName);

    private static readonly SearchValues<char> Dots = SearchValues.Create(Shared.TextCharacters.NewsNameDots);

    // 王嫌 is a suspect, 王董 a chairman: the anonymised form carries its role.
    private static string? AnonymousRole(string kind) => kind switch
    {
        "嫌" or "嫌犯" or "嫌疑人" => "嫌犯",
        "被告" => "被告",
        "董" or "董事長" => "董事長",
        "負責人" => "負責人",
        "員警" => "員警",
        _ => null,
    };

    // 王男 and 王嫌 are names only standing alone: not inside a word (主張男女), followed by what follows a name.
    private static bool StandsAlone(string text, Match m)
    {
        var before = m.Index > 0 ? text[m.Index - 1] : ' ';
        var after = m.Index + m.Length < text.Length ? text[m.Index + m.Length] : ' ';
        return (!CjkText.IsCjk(before) || "與和及將由對向讓名的".Contains(before, StringComparison.Ordinal))
            && (!CjkText.IsCjk(after) || AfterName.Contains(after, StringComparison.Ordinal));
    }

    private static string? RoleBefore(string text, int at)
    {
        var before = text.AsSpan(0, at);
        foreach (var role in Roles)
            if (before.EndsWith(role, StringComparison.Ordinal))
                return before.Length > role.Length && before[^(role.Length + 1)] == '前' ? "前" + role : role;
        return null;
    }

    // Longest first: 主任檢察官 before 檢察官, 共同被告 before 被告.
    private static readonly string[] Roles =
    [
        "主任檢察官", "共同被告", "立法委員", "副董事長", "嫌疑人", "檢察官", "審判長", "辯護人", "董事長", "總經理", "負責人", "執行長",
        "監察人", "被害人", "告訴人", "業務員", "被告", "嫌犯", "犯嫌", "法官", "律師", "董事", "會計", "立委", "議員", "市長", "縣長",
        "鄉長", "里長", "部長", "局長", "處長", "署長", "院長", "主任", "警員", "員警", "警官", "證人", "理專", "經理", "主管",
    ];

    /// <summary>The text ends with one of the role words the digest reads before a name (<see cref="Roles"/>).</summary>
    internal static bool EndsWithRoleWord(ReadOnlySpan<char> text)
    {
        foreach (var role in Roles)
            if (text.EndsWith(role, StringComparison.Ordinal)) return true;
        return false;
    }

    private static readonly HashSet<string> SuspectRoles = new(["被告", "共同被告", "嫌犯", "犯嫌", "嫌疑人"], StringComparer.Ordinal);
    private static readonly HashSet<string> VictimRoles = new(["被害人", "告訴人"], StringComparer.Ordinal);
    private static readonly HashSet<string> OfficialRoles = new(["主任檢察官", "檢察官", "審判長", "法官", "律師", "辯護人", "警員", "員警", "警官"], StringComparer.Ordinal);

    // A role word says the party; none says nothing (no one is a suspect by default).
    private static NewsParty? Party(IReadOnlyList<string> roles)
    {
        var plain = roles.Select(r => r.TrimStart('前')).ToList();
        if (plain.Exists(SuspectRoles.Contains)) return NewsParty.Suspect;
        if (plain.Exists(VictimRoles.Contains)) return NewsParty.Victim;
        if (plain.Contains("證人")) return NewsParty.Witness;
        return plain.Exists(OfficialRoles.Contains) ? NewsParty.Official : null;
    }

    private static readonly Regex RoleThenNamePattern = new($"(?:{string.Join('|', Roles)})(?<name>\\p{{IsCJKUnifiedIdeographs}}{{2,4}})");

    private static Regex RoleThenName() => RoleThenNamePattern;

    // A dateline's closing bracket (〔記者／臺北報導〕, 【記者／台北報導】) opens the lead's first clause.
    [GeneratedRegex(@"(?<=^|[，,。！？；\n、「」『』〕】]|而|但|則|另外|隨後|其後|後來|至於)(?<name>\p{IsCJKUnifiedIdeographs}{2,4}?)(?:也|亦|則|已|均)?(?=遭到|遭|被|獲|涉嫌|涉及|坦承|供稱|否認)", RegexOptions.Multiline)]
    private static partial Regex ClauseOpeningName();

    [GeneratedRegex(@"(?<surname>張簡|歐陽|范姜|周黃|江謝|張廖|\p{IsCJKUnifiedIdeographs})(?:(?<named>姓)(?<kind>男子|女子|男童|女童|少年|少女|嫌犯|嫌疑人|被告|婦人|老翁|負責人|董事長|業者|員警|移工|商人|男|女)|(?<kind>男|女|嫌|翁|婦|某|董|童))")]
    private static partial Regex Anonymised();

    [GeneratedRegex(@"(?<head>\p{IsCJKUnifiedIdeographs}{1,4})(?<dot>[·．・‧•])(?<tail>\p{IsCJKUnifiedIdeographs}{1,6})")]
    private static partial Regex DottedName();

    [GeneratedRegex(@"(?<name>\p{IsCJKUnifiedIdeographs}{2,3})[（(]化名[）)]")]
    private static partial Regex Pseudonym();

    [GeneratedRegex(@"(?:少年|少女|男童|女童|被害人|告訴人|證人|被告|嫌犯)[A-ZＡ-Ｚ甲乙丙丁]")]
    private static partial Regex LetteredParty();

    private static List<(NewsPerson Person, IReadOnlyList<(int At, int Length)> Mentions)> People(string text, List<Mention> mentions) =>
        mentions.GroupBy(m => m.Key, StringComparer.Ordinal)
            .OrderBy(g => g.Key == ProfileKey ? 0 : g.First().Match == NewsMatch.ProfileSurname ? 1 : 2).ThenBy(g => g.First().At)
            .Take(MaxPeople)
            .Select(g =>
            {
                var roles = g.Select(m => m.Role).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
                // An occupation the roles already list (董事長王大明) is not repeated.
                var identifiers = NewsIdentifiers.Read(text, g.Select(m => m.Name))
                    .Where(i => i.Kind != NewsIdentifierKind.Occupation || !roles.Contains(i.Text!, StringComparer.Ordinal)).ToList();
                var person = new NewsPerson((g.FirstOrDefault(m => !m.Anonymous) ?? g.First()).Name, g.First().Match, roles, Party(roles), g.Count(), identifiers);
                return (person, (IReadOnlyList<(int, int)>)g.Select(m => (m.At, m.Length)).ToList());
            })
            .ToList();

}
