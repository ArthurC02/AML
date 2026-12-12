using System.Buffers;
using System.ComponentModel;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading;

public enum NewsIdentifierKind { Gender, Age, BirthDate, IdNumber, Nationality, Residence, Occupation, Employer }

public sealed record NewsIdentifier(
    [property: Description("GENDER（性別）、AGE（年齡）、BIRTH_DATE（出生日期或年次）、ID_NUMBER（身分證字號，已遮罩）、NATIONALITY（國籍）、RESIDENCE（住居地或籍貫）、OCCUPATION（職業或職稱）、EMPLOYER（任職機構）")] NewsIdentifierKind Kind,
    [property: Description("報導原文；身分證字號時為 null，見 number")][property: Sensitivity(Sensitivity.Personal)] string? Text,
    [property: Description("身分證字號，已遮罩；其他種類時為 null")][property: Sensitivity(Sensitivity.Identifier)] string? Number = null);

/// <summary>Restates what is written next to a name and decides nothing (watchlist-and-adverse-information.md#news-digest).</summary>
public static partial class NewsIdentifiers
{
    private const int MaxForms = 20, MaxPerForm = 200, MaxAfter = 200, MaxEngaged = 300, MaxBefore = 24, MaxFound = 20, MaxPeel = 6, MaxCommaItems = 6, MaxBracketItems = 12;

    /// <param name="wholeMentions">Not where a form may end another person's name (歐陽張文華): for a value that may conclude.</param>
    /// <param name="bounded">Called when a bound stops the read, so something next to a name may go unread.</param>
    public static IReadOnlyList<NewsIdentifier> Read(string text, IEnumerable<string> forms, bool wholeWords = false, bool wholeMentions = false, Action? bounded = null)
    {
        // The reading fold: every value below is cut from this text, so its digits are already ASCII.
        text = TextFolding.ForReading(text);
        var found = new Collected(bounded);
        var distinct = forms.Where(f => f.Length >= 2).Select(TextFolding.ForReading).Distinct(StringComparer.Ordinal).ToList();
        if (distinct.Count > MaxForms) bounded?.Invoke();
        foreach (var form in distinct.Take(MaxForms)) ReadForm(text, form, wholeWords, wholeMentions, found, bounded);
        return found.Items;
    }

    /// <summary>What one read keeps: distinct values, an ID number masked, at most MaxFound.</summary>
    private sealed class Collected(Action? bounded)
    {
        public List<NewsIdentifier> Items { get; } = [];
        public bool Full => Items.Count >= MaxFound;

        public void Add(NewsIdentifierKind kind, string value)
        {
            value = value.Trim();
            if (kind == NewsIdentifierKind.IdNumber) value = CjkText.Mask(IdCore().Match(value).Value);
            // An ID number is only ever kept masked, in its own field: any other item holding one is dropped.
            else if (IdCore().IsMatch(value)) return;
            if (value.Length == 0 || Items.Exists(f => f.Kind == kind && (f.Text ?? f.Number) == value)) return;
            if (Full) { bounded?.Invoke(); return; }
            Items.Add(kind == NewsIdentifierKind.IdNumber ? new(kind, null, value) : new(kind, value));
        }

        /// <summary>An item kept only when it is an identifier by itself.</summary>
        public void AddItem(string item)
        {
            if (Kind(item) is { } kind) Add(kind, item);
        }
    }

    private static void ReadForm(string text, string form, bool wholeWords, bool wholeMentions, Collected found, Action? bounded)
    {
        if (text.Contains(form, StringComparison.Ordinal) && AnonymisedGender().Match(form) is { Success: true } g) found.Add(NewsIdentifierKind.Gender, g.Groups["g"].Value);
        var at = 0;
        var asWord = wholeWords && !form.Any(CjkText.IsCjk);
        for (var n = 0; n < MaxPerForm && !found.Full && (at = text.IndexOf(form, at, StringComparison.Ordinal)) >= 0; n++, at += form.Length)
            ReadMention(text, at, form.Length, asWord, wholeMentions, found, bounded);
        if (at >= 0 && text.IndexOf(form, at, StringComparison.Ordinal) >= 0) bounded?.Invoke();
    }

    private static void ReadMention(string text, int at, int length, bool asWord, bool wholeMentions, Collected found, Action? bounded)
    {
        var end = at + length;
        if (asWord && (InWord(text, at - 1) || InWord(text, end))) return;
        if (wholeMentions && !StatedAges.IsWholeMention(text, at, end)) return;
        After(text, end, found, bounded);
        PartyLines(text, end, found);
        Before(text[Math.Max(0, at - MaxBefore)..at], found);
        Engaged(text, end, found);
    }

    private static bool InWord(string text, int i) =>
        i >= 0 && i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] is '-' or '\'' or '’' || char.GetUnicodeCategory(text[i]) == System.Globalization.UnicodeCategory.NonSpacingMark);

    private static void After(string text, int end, Collected found, Action? bounded)
    {
        var cut = text.Length - end > MaxAfter;
        var rest = text.AsSpan(end, Math.Min(MaxAfter, text.Length - end)).ToString();
        var spaced = rest.Length > 0 && char.IsWhiteSpace(rest[0]) && rest[0] != '\n';
        rest = rest.TrimStart(InlineSpaces);
        if (rest.Length == 0) return;
        if (rest[0] is '（' or '(') { Bracketed(rest, cut, found, bounded); return; }
        if (rest[0] is '，' or ',' || spaced) { Listed(rest, cut, found, bounded); return; }
        if (AgeRightAfter().Match(rest) is { Success: true } a) found.Add(NewsIdentifierKind.Age, a.Groups["a"].Value);
        else if (OccupationAfter().Match(rest) is { Success: true } o) found.Add(NewsIdentifierKind.Occupation, o.Value);
        else if (HomeAt().Match(rest) is { Success: true } h && !NotAHome().IsMatch(h.Groups["p"].Value)) found.Add(NewsIdentifierKind.Residence, h.Groups["p"].Value);
    }

    private static void Bracketed(string rest, bool cut, Collected found, Action? bounded)
    {
        var close = rest.IndexOfAny(['）', ')'], 1);
        var inside = rest[1..(close < 0 ? rest.Length : close)];
        var stop = inside.AsSpan().IndexOfAny(SentenceEnds);
        if (stop >= 0) inside = inside[..stop];
        else if (close < 0 && cut) bounded?.Invoke();
        var items = inside.Split(ItemSeparators);
        if (items.Length > MaxBracketItems) bounded?.Invoke();
        foreach (var item in items.Take(MaxBracketItems)) found.AddItem(item);
    }

    // Only items that are identifiers by themselves: the first other clause ends the list, and then no bound was met.
    private static void Listed(string rest, bool cut, Collected found, Action? bounded)
    {
        var list = rest[0] is '，' or ',' ? rest[1..] : rest;
        var stop = list.AsSpan().IndexOfAny(ListEnds);
        if (stop >= 0) list = list[..stop];
        var items = list.Split(ListSeparators, StringSplitOptions.RemoveEmptyEntries);
        var count = Math.Min(items.Length, MaxCommaItems);
        var read = 0;
        while (read < count && ListItemKind(items[read]) is { } kind) found.Add(kind, items[read++]);
        if (read == count && (items.Length > MaxCommaItems || (stop < 0 && cut))) bounded?.Invoke();
    }

    private static NewsIdentifierKind? ListItemKind(string item) =>
        Kind(item) is { } kind && kind is not (NewsIdentifierKind.Occupation or NewsIdentifierKind.Employer) ? kind : null;

    // A judgment writes a party over several lines: the next ones, while they are an ID number or a residence.
    private static void PartyLines(string text, int end, Collected found)
    {
        var at = text.IndexOf('\n', end);
        if (at - end > MaxPartyLine) return;
        for (var n = 0; n < MaxPartyLines && at >= 0; n++) at = AddPartyLine(text, at, found);
    }

    // The line after the break at `at`; the next break, or -1 when the line is no ID number or residence and ends the party.
    private static int AddPartyLine(string text, int at, Collected found)
    {
        var next = text.IndexOf('\n', at + 1);
        var line = text[(at + 1)..(next < 0 ? text.Length : next)].Trim();
        if (Kind(line) is null && line.AsSpan().IndexOfAny(PartyLineEnds) is var stop and >= 0) line = line[..stop];
        var kind = Kind(line);
        // A bare place on a line of its own is a heading or a dateline, not the party's home.
        if (kind is not (NewsIdentifierKind.IdNumber or NewsIdentifierKind.Residence) || (kind == NewsIdentifierKind.Residence && !HomeWord().IsMatch(line))) return -1;
        found.Add(kind.Value, line);
        return next;
    }

    // A judgment's sentencing reasons (從事水電工作), in the clause naming the person; a role in the offence (車手) or a
    // relative's job is not an occupation.
    private static void Engaged(string text, int end, Collected found)
    {
        var sentence = text.AsSpan(end, Math.Min(MaxEngaged, text.Length - end));
        if (sentence.IndexOfAny(EngagedEnds) is var stop and >= 0) sentence = sentence[..stop];
        if (Relative().IsMatch(sentence)) return;
        if (EngagedIn().Match(sentence.ToString()) is not { Success: true } m || CrimeRole().IsMatch(m.Groups["o"].Value)) return;
        var job = m.Groups["o"].Value;
        // 從事虛擬貨幣買賣 is conduct, 從事水電工作 and 擔任營業員 an occupation.
        if (!m.Groups["work"].Success && !Occupations.Any(o => job.EndsWith(o, StringComparison.Ordinal)) && !TradeEnd().IsMatch(job)) return;
        found.Add(EmployerItem().IsMatch(job) ? NewsIdentifierKind.Employer : NewsIdentifierKind.Occupation, job);
    }

    // 臺中市 | 45歲 | 男子 | 王大明; spaces dropped, as judgments space out titles (法　官).
    private static void Before(string before, Collected found)
    {
        var cut = before.AsSpan().LastIndexOfAny(ClauseBreaks);
        string? run = TextSpacing.RemoveWhiteSpace(before[(cut + 1)..]).TrimEnd('的');
        for (var i = 0; i < MaxPeel && run is { Length: > 0 }; i++) run = Peeled(run, found);
    }

    // The run before the identifier read off its end, or null when its end is none.
    private static string? Peeled(string run, Collected found)
    {
        Match m;
        if ((m = GenderBefore().Match(run)).Success) found.Add(NewsIdentifierKind.Gender, m.Value[..1]);
        else if ((m = AgeBefore().Match(run)).Success) found.Add(NewsIdentifierKind.Age, m.Groups["a"].Value);
        else if ((m = NationalityBefore().Match(run)).Success) found.Add(NewsIdentifierKind.Nationality, m.Value);
        else if ((m = PlaceBefore().Match(run)).Success) found.Add(NewsIdentifierKind.Residence, m.Groups["p"].Value);
        else if ((m = OccupationBefore().Match(run)).Success) found.Add(NewsIdentifierKind.Occupation, m.Value);
        else return null;
        return run[..m.Index].TrimEnd('的');
    }

    private static NewsIdentifierKind? Kind(string item)
    {
        var h = item.Trim(); // cut from the folded text: its digits are ASCII
        if (h.Length == 0) return null;
        if (GenderItem().IsMatch(h)) return NewsIdentifierKind.Gender;
        if (AgeItem().IsMatch(h)) return NewsIdentifierKind.Age;
        if (BirthItem().IsMatch(h)) return NewsIdentifierKind.BirthDate;
        if (IdItem().IsMatch(h)) return NewsIdentifierKind.IdNumber;
        if (NationalityItem().IsMatch(h)) return NewsIdentifierKind.Nationality;
        if (ResidenceItem().IsMatch(h)) return NewsIdentifierKind.Residence;
        if (EmployerItem().IsMatch(h)) return NewsIdentifierKind.Employer;
        return h.Length <= 12 && (Occupations.Any(o => h.EndsWith(o, StringComparison.Ordinal)) || TradeItem().IsMatch(h)) ? NewsIdentifierKind.Occupation : null;
    }

    private static readonly SearchValues<char> SentenceEnds = SearchValues.Create(TextCharacters.CjkSentenceOrLineEnds);
    private static readonly SearchValues<char> PartyLineEnds = SearchValues.Create(TextCharacters.InlineSpaces + "（(，,。；");
    private const int MaxPartyLines = 3, MaxPartyLine = 60;
    private static readonly SearchValues<char> EngagedEnds = SearchValues.Create(TextCharacters.CjkSentenceOrLineEnds + "，,");
    private static readonly SearchValues<char> ListEnds = SearchValues.Create(TextCharacters.CjkSentenceOrLineEnds + "（(");
    private static readonly char[] ItemSeparators = ['，', ',', '、', '；', ';', '/', '／'];
    private static readonly char[] InlineSpaces = TextCharacters.InlineSpaces.ToCharArray();
    private static readonly char[] ListSeparators = ['，', ',', .. InlineSpaces];
    private static readonly SearchValues<char> ClauseBreaks = SearchValues.Create(TextCharacters.CjkSentenceOrLineEnds + "，,、「」『』（）()：:");

    // Not party words (被告, 證人): those are roles, read by the digest.
    private static readonly string[] Occupations =
    [
        "副董事長", "董事長", "總經理", "副總經理", "負責人", "執行長", "監察人", "業務員", "董事", "會計", "立法委員", "立委", "議員", "議長",
        "市長", "縣長", "鄉長", "鎮長", "村長", "里長", "部長", "局長", "處長", "署長", "院長", "主任", "經理", "主管", "理專", "襄理",
        "協理", "副總", "總監", "廠長", "店長", "組長", "課長", "科長", "秘書", "助理", "專員", "行員", "營業員", "職員", "員工", "店員",
        "司機", "工程師", "醫師", "護理師", "藥師", "教師", "老師", "教授", "校長", "律師", "會計師", "代書", "地政士", "仲介", "房仲",
        "顧問", "業者", "老闆", "老闆娘", "商人", "工人", "粗工", "技工", "技師", "廚師", "學生", "軍人", "公務員", "主委", "委員",
        "檢察官", "法官", "警員", "員警", "警官", "記者", "保全", "移工", "看護", "書記官長", "書記官", "檢察長", "審判長", "理事長",
        "分局長", "大隊長", "隊長", "司長", "次長", "主任委員", "典獄長", "總統", "主任秘書", "研究員", "總幹事", "客服", "小編", "攤販",
        "學徒", "零工", "清潔員", "美甲師", "美髮師", "設計師", "業務", "外送員", "通譯",
    ];

    private static readonly string OccupationAlternatives =
        $"(?:副|前|代理|常務|政務|主任|執業|承辦)?(?:{string.Join('|', Occupations.OrderByDescending(o => o.Length))})";

    private const string AgeNumber = "(?:\\d{1,3}|[〇零一二兩三四五六七八九十廿卅百]{1,5})\\s?(?:足|周|週)?歲";
    private const string Countries = "中華民國|中國大陸|大陸|中國|香港|澳門|越南|印尼|泰國|菲律賓|馬來西亞|新加坡|日本|南韓|韓國|北韓|緬甸|柬埔寨|寮國|印度|美國|加拿大|英國|法國|德國|俄羅斯|澳洲|紐西蘭|巴西|土耳其|奈及利亞|外";
    private const string Places = "臺北|台北|新北|桃園|臺中|台中|臺南|台南|高雄|基隆|新竹|苗栗|彰化|南投|雲林|嘉義|屏東|宜蘭|花蓮|臺東|台東|澎湖|金門|連江|馬祖";
    private const string GenderNouns = "男子|女子|男性|女性|男童|女童";

    [GeneratedRegex(@"^(?:[\p{IsCJKUnifiedIdeographs}A-Za-zＡ-Ｚ](?<g>[男女])|\p{IsCJKUnifiedIdeographs}{1,2}姓(?<g>[男女])\p{IsCJKUnifiedIdeographs}?)$")]
    private static partial Regex AnonymisedGender();

    [GeneratedRegex($@"^\s?(?:今年|現年|時年)\s?(?<a>{AgeNumber})|^(?<a>\d{{1,3}}\s?歲)")]
    private static partial Regex AgeRightAfter();

    [GeneratedRegex($"(?:{GenderNouns})$")]
    private static partial Regex GenderBefore();

    [GeneratedRegex($"(?<![\\d〇零一二兩三四五六七八九十廿卅百]|滿|約|逾|近|超過|未滿|年滿)(?<a>{AgeNumber})$")]
    private static partial Regex AgeBefore();

    [GeneratedRegex($"(?:{Countries})籍$")]
    private static partial Regex NationalityBefore();

    [GeneratedRegex($@"(?<p>(?:{Places})(?:市|縣)?(?:\p{{IsCJKUnifiedIdeographs}}{{1,3}}?[區鄉鎮])?)(?:籍)?$")]
    private static partial Regex PlaceBefore();

    private static readonly Regex OccupationBeforePattern = new($"{OccupationAlternatives}$");
    private static readonly Regex OccupationAfterPattern = new($"^{OccupationAlternatives}");

    private static Regex OccupationBefore() => OccupationBeforePattern;

    private static Regex OccupationAfter() => OccupationAfterPattern;

    [GeneratedRegex(@"^(?:從事|擔任|任職)?\p{IsCJKUnifiedIdeographs}{1,6}(?:業|工作|工)$")]
    private static partial Regex TradeItem();

    [GeneratedRegex(@"(?:從事|現職為?|任職於?|受僱於?|現擔任|擔任)(?<o>\p{IsCJKUnifiedIdeographs}{2,15}?)(?:(?<work>之?工作)|職務|一職|[，,、；)）]|$)")]
    private static partial Regex EngagedIn();

    [GeneratedRegex(@"\p{IsCJKUnifiedIdeographs}[業工員師]$")]
    private static partial Regex TradeEnd();

    [GeneratedRegex(@"車手|收水|收簿|取簿|取款|提款|人頭|水房|話務|機房|詐欺|詐騙|集團|幹部|成員|共犯|角色|工作機會|犯罪|不法|非法|款項|本案|報酬|掩護|罪嫌|用途|之")]
    private static partial Regex CrimeRole();

    [GeneratedRegex(@"^[男女]性?$")]
    private static partial Regex GenderItem();

    [GeneratedRegex($@"^(?:今年|現年|時年)?\s?{AgeNumber}$")]
    private static partial Regex AgeItem();

    [GeneratedRegex(@"^(?:民國)?\s?\d{2,4}\s?年(?:\s?\d{1,2}\s?月(?:\s?\d{1,2}\s?日)?)?\s?出?生$|^\d{2,3}\s?年次$")]
    private static partial Regex BirthItem();

    // A national ID's shape only (TaiwanNationalId's letters, also full width; its gender digits half width only), no check digit: a masked one is read too.
    [GeneratedRegex(@"^(?:(?:國民)?身分證(?:統一編號|字號|號碼)?\s?[:：]?\s?)?[" + TaiwanNationalId.Letters + "Ａ-Ｚ][" + TaiwanNationalId.GenderDigits + TextCharacters.IdNumberMasks + @"][\d" + TextCharacters.IdNumberMasks + "]{8}號?$")]
    private static partial Regex IdItem();

    [GeneratedRegex("[" + TaiwanNationalId.Letters + "Ａ-Ｚ][" + TaiwanNationalId.GenderDigits + "１２" + TextCharacters.IdNumberMasks + @"][\d０-９" + TextCharacters.IdNumberMasks + "]{8}")]
    private static partial Regex IdCore();

    [GeneratedRegex(@"^\p{IsCJKUnifiedIdeographs}{1,8}籍(?:人士|男子|女子|勞工|移工|配偶|人)?$")]
    private static partial Regex NationalityItem();

    // Opens with a city or county (not 住院治療); a published judgment masks parts of it.
    [GeneratedRegex($@"^(?:住|居住|住居|設籍|戶籍)?(?:在|於)?(?:{Places})[\p{{IsCJKUnifiedIdeographs}}\d{TextCharacters.AddressMasks}之\-]{{0,30}}$")]
    private static partial Regex ResidenceItem();

    [GeneratedRegex("^(?:住|居|設籍|戶籍)")]
    private static partial Regex HomeWord();

    [GeneratedRegex($@"^(?:位於|位在)(?<p>(?:{Places})[\p{{IsCJKUnifiedIdeographs}}\d０-９{TextCharacters.AddressMasks}之\-]{{0,30}}?)(?:之|的)?(?:住處|住所|居所|住居所|租屋處|戶籍地)")]
    private static partial Regex HomeAt();

    // 位於臺中市之公司及住處 names two places, the first not a home.
    [GeneratedRegex("公司|辦公|工廠|銀行|商行|店|及|與|和")]
    private static partial Regex NotAHome();

    // Never a clause about one (涉嫌詐欺某某銀行款項).
    [GeneratedRegex(@"^(?:任職於?|受僱於?)?(?!.*(?:涉|款|詐|騙|前往|向))[\p{IsCJKUnifiedIdeographs}A-Za-z0-9]{0,20}?(?:股份有限公司|有限公司|公司|銀行|證券|集團|企業社|企業|商行|工作室|事務所|診所|醫院|協會|基金會|農會)\p{IsCJKUnifiedIdeographs}{0,8}$")]
    private static partial Regex EmployerItem();

    [GeneratedRegex(@"[之其](?:妻|夫|子|女|父|母|兄|弟|姊|妹)|配偶|女友|男友")]
    private static partial Regex Relative();
}
