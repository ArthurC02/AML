using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading;

public static partial class NewsDigests
{
    // Every other occurrence of a name found so is a mention too.
    private static List<Mention> Mentions(string text, List<string> names, HashSet<string> surnames)
    {
        var found = new List<Mention>();
        var shown = names.FirstOrDefault(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));
        foreach (var name in names.OrderByDescending(n => n.Length))
            AddAll(found, text, name, ProfileKey, shown ?? name, NewsMatch.ProfileName);
        foreach (var name in OtherNames(text).Distinct(StringComparer.Ordinal).Take(MaxPeople))
        {
            // Only the Profile's own name is theirs: 王明 is not 王明華.
            var profile = names.Contains(name, StringComparer.OrdinalIgnoreCase);
            AddAll(found, text, name, profile ? ProfileKey : name, profile ? shown ?? name : name, profile ? NewsMatch.ProfileName : NewsMatch.OtherPerson);
        }
        // The count is checked after the next match is read, as a loop that breaks at the bound reads it.
        foreach (var m in NativeNameForms.Anonymised().Matches(text).TakeWhile(_ => found.Count < MaxFound)) AddAnonymous(found, text, m, surnames);
        return LinkAliases(OnePerPlace(text, found));
    }

    private static List<string> OtherNames(string text) =>
    [
        .. RoleThenName().Matches(text).Take(MaxMentions).Concat(ClauseOpeningName().Matches(text).Take(MaxMentions))
            .Select(m => (Name: TrimName(m.Groups["name"].Value), At: m.Groups["name"].Index))
            .Where(x => x.Name is not null && !HoldsOrganisation(text, x.At, x.Name.Length)).Select(x => x.Name!),
        .. DottedName().Matches(text).Take(MaxMentions).Select(Dotted).OfType<string>(),
        .. Pseudonym().Matches(text).Take(MaxMentions).Select(m => m.Groups["name"].Value),
        .. LetteredParty().Matches(text).Take(MaxMentions).Select(m => m.Value),
    ];

    private static void AddAnonymous(List<Mention> found, string text, Match m, HashSet<string> surnames)
    {
        var surname = m.Groups["surname"].Value;
        if (surname.Length == 1 && !StageGlossary.CommonSurnames.Contains(surname[0], StringComparison.Ordinal)) return;
        if (!m.Groups["named"].Success && !StandsAlone(text, m)) return;
        found.Add(new(m.Index, m.Length, "~" + surname, m.Value, surnames.Contains(surname) ? NewsMatch.ProfileSurname : NewsMatch.OtherPerson,
            AnonymousRole(m.Groups["kind"].Value), Anonymous: true));
    }

    // One mention per place, the longest; then the role written just before it.
    private static List<Mention> OnePerPlace(string text, List<Mention> found)
    {
        var kept = new List<Mention>();
        var end = 0;
        foreach (var m in found.OrderBy(m => m.At).ThenByDescending(m => m.Length).TakeWhile(_ => kept.Count < MaxMentions)) end = Keep(kept, text, m, end);
        return kept;
    }

    // The end of the place the mention takes, or of the place before it when the mention falls inside that one.
    private static int Keep(List<Mention> kept, string text, Mention m, int end)
    {
        if (m.At < end) return end;
        kept.Add(m with { Role = m.Role ?? RoleBefore(text, m.At) });
        return m.At + m.Length;
    }

    // 王男 is the person named in full with that surname only when exactly one is, as Taiwanese reporting splits them.
    private static List<Mention> LinkAliases(List<Mention> kept)
    {
        var fullBySurname = kept.Where(m => !m.Anonymous && CjkText.IsCjk(m.Name[0]) && !m.Name.AsSpan().ContainsAny(Dots))
            .GroupBy(m => NativeNameForms.Surname(m.Name), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.DistinctBy(m => m.Key, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        return kept.Select(m => m.Anonymous && fullBySurname.TryGetValue(m.Key[1..], out var full) && full.Count == 1
            ? m with { Key = full[0].Key, Match = full[0].Match }
            : m).ToList();
    }

    // MaxPerName, so one name cannot crowd out the others; 王明 in 王明華 is not a mention.
    private static void AddAll(List<Mention> found, string text, string name, string key, string shown, NewsMatch match)
    {
        var added = 0;
        // At the cap nothing more is searched: the rest of a long text may hold only longer names.
        for (var at = NextMention(text, name, 0); at >= 0; at = added < MaxPerName ? NextMention(text, name, at + name.Length) : -1)
        {
            found.Add(new(at, name.Length, key, shown, match, null));
            added++;
        }
    }

    private static int NextMention(string text, string name, int from)
    {
        var at = text.IndexOf(name, from, StringComparison.OrdinalIgnoreCase);
        while (at >= 0 && GoesOnAsLongerName(text, name, at)) at = text.IndexOf(name, at + name.Length, StringComparison.OrdinalIgnoreCase);
        return at;
    }

    // A two-character name followed by an ideograph that neither follows a name nor starts a role.
    private static bool GoesOnAsLongerName(string text, string name, int at)
    {
        var next = at + name.Length;
        return name.Length == 2 && next < text.Length && CjkText.IsCjk(text[next]) && !AfterName.Contains(text[next], StringComparison.Ordinal)
            && !StageText.StartsWithAny(text.AsSpan(next), Roles);
    }

    // 被告王明涉嫌 reads 王明涉 as a name, cut a character earlier.
    // ponytail: fixed character lists; a name ending in one (陳志於) is cut, one ending in 局 (林志局) dropped.
    private static string? TrimName(string candidate)
    {
        var compound = candidate.Length >= 3 && NativeNameForms.CompoundSurnames.Contains(candidate[..2]);
        int min = compound ? 3 : 2, max = compound ? 4 : 3;
        var name = candidate.Length > max ? candidate[..max] : candidate;
        if (name.Length > min && AfterName.Contains(name[^1], StringComparison.Ordinal)) name = name[..^1];
        if (name.Length < min) return null;
        var given = name[(compound ? 2 : 1)..];
        if (!compound && !StageGlossary.CommonSurnames.Contains(name[0], StringComparison.Ordinal)) return null;
        if (NotGivenName.Contains(given[0], StringComparison.Ordinal)) return null;
        return given.Length == 2 && Organisation.Contains(given[1], StringComparison.Ordinal) ? null : name;
    }

    // An organisation word starts inside the candidate or right after it (林口分局); an asset word anywhere in it.
    private static bool HoldsOrganisation(string text, int at, int length)
    {
        var k = 0;
        while (k <= length && at + k < text.Length && !OrganisationOrAssetAt(text.AsSpan(at + k), k, length)) k++;
        return k <= length && at + k < text.Length;
    }

    private static bool OrganisationOrAssetAt(ReadOnlySpan<char> rest, int k, int length) =>
        (k > 0 && StageText.StartsWithAny(rest, OrganisationWords)) || (k < length && StageText.StartsWithAny(rest, AssetWords));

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

    // 被告約翰·史密斯: the head kept from its first transliteration character.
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

    private static readonly SearchValues<char> Dots = SearchValues.Create(SharedKernel.TextCharacters.NewsNameDots);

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

    private static string? RoleBefore(string text, int at) => WordBefore(text, at, Roles);

    /// <summary>The first of the words that ends the text before at, with a 前 written before it.</summary>
    internal static string? WordBefore(string text, int at, string[] words)
    {
        var before = text.AsSpan(0, at);
        if (StageText.EndingWord(before, words) is not { } word) return null;
        return before.Length > word.Length && before[^(word.Length + 1)] == '前' ? "前" + word : word;
    }

    // Longest first.
    private static readonly string[] Roles =
    [
        "主任檢察官", "共同被告", "立法委員", "副董事長", "嫌疑人", "檢察官", "審判長", "辯護人", "董事長", "總經理", "負責人", "執行長",
        "監察人", "被害人", "告訴人", "業務員", "被告", "嫌犯", "犯嫌", "法官", "律師", "董事", "會計", "立委", "議員", "市長", "縣長",
        "鄉長", "里長", "部長", "局長", "處長", "署長", "院長", "主任", "警員", "員警", "警官", "證人", "理專", "經理", "主管",
    ];

    internal static bool EndsWithRoleWord(ReadOnlySpan<char> text) => StageText.EndsWithAny(text, Roles);

    private static readonly HashSet<string> SuspectRoles = new(["被告", "共同被告", "嫌犯", "犯嫌", "嫌疑人"], StringComparer.Ordinal);
    private static readonly HashSet<string> VictimRoles = new(["被害人", "告訴人"], StringComparer.Ordinal);
    private static readonly HashSet<string> OfficialRoles = new(["主任檢察官", "檢察官", "審判長", "法官", "律師", "辯護人", "警員", "員警", "警官"], StringComparer.Ordinal);

    // No one is a suspect by default.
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
                var identifiers = NewsIdentifiers.Read(text, g.Select(m => m.Name))
                    .Where(i => i.Kind != NewsIdentifierKind.Occupation || !roles.Contains(i.Text!, StringComparer.Ordinal)).ToList();
                var person = new NewsPerson((g.FirstOrDefault(m => !m.Anonymous) ?? g.First()).Name, g.First().Match, roles, Party(roles), g.Count(), identifiers);
                return (person, (IReadOnlyList<(int, int)>)g.Select(m => (m.At, m.Length)).ToList());
            })
            .ToList();

}
