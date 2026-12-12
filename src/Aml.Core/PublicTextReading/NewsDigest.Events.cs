using System.Buffers;
using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;

namespace Aml.Core.PublicTextReading;

public static partial class NewsDigests
{
    // Linear in the text: slots are read once, each actor found by a binary search over the mentions, MaxTriggers in all.
    private static List<NewsEvent> Events(string text, string blanked, List<Mention> mentions, Dictionary<string, string> shownAs, PartialDate? published,
        int? latestYear, List<int> at)
    {
        var events = new List<NewsEvent>();
        using var triggers = StageText.Spans(blanked, 0, blanked.Length, StageText.SentenceEnds).Where(x => x.Length > 0)
            .SelectMany(x => new Sentence(text, blanked, x.Start, x.Length, published, latestYear).Clauses())
            .SelectMany(c => c.Triggers(), (c, t) => (Clause: c, t.Type, t.Match))
            .Take(MaxTriggers).GetEnumerator();
        // The count is checked before the next trigger is read, so no clause past the last event is read.
        while (events.Count < MaxEvents && triggers.MoveNext())
            AddEvent(events, at, blanked, mentions, shownAs, triggers.Current);
        return events;
    }

    private static void AddEvent(List<NewsEvent> events, List<int> at, string blanked, List<Mention> mentions, Dictionary<string, string> shownAs,
        (Clause Clause, NewsEventType Type, Match Match) trigger)
    {
        var (clause, type, m) = trigger;
        var sentence = clause.Sentence;
        var actor = Actor(mentions, sentence.Start, clause.Start, clause.Length, clause.Start + m.Index, clause.HasPronoun);
        var certainty = Certainty(clause.Blanked, m, clause.ModalEnd, clause.UnderCondition);
        if (!sentence.Seen.Add((type, actor?.Key, certainty))) return;
        // A date belongs to its own clause; the penalty, probation and finality run over clauses, so they come from the sentence.
        // ponytail: two people sentenced in one sentence share its penalties; split by clause if that shows up.
        var (own, all) = (clause.Slots, sentence.Slots);
        events.Add(new NewsEvent(type, certainty, Source(blanked, sentence.Start, clause.Start + m.Index), actor is null ? null : shownAs[actor.Key], actor?.Match,
            own.Date, own.DateValue, own.Agency ?? all.Agency, all.Offences, all.Categories, own.Amount ?? all.Amount,
            type == NewsEventType.Conviction ? all.Penalty : null,
            type == NewsEventType.Indictment ? own.RequestedPenalty ?? all.RequestedPenalty : null,
            type is NewsEventType.Conviction or NewsEventType.Acquittal or NewsEventType.NonIndictment && certainty == NewsCertainty.Stated && all.Final,
            Quote(sentence.Text)));
        at.Add(sentence.Start + (sentence.Text.Length - sentence.Text.TrimStart().Length)); // where the quote starts: Quote trims the sentence
    }

    /// <summary>Slots read once, when an event first needs them; one event per type, actor and certainty.</summary>
    private sealed class Sentence(string text, string blanked, int start, int length, PartialDate? published, int? latestYear)
    {
        private string? _text;
        private Slots? _slots;
        private HashSet<(NewsEventType, string?, NewsCertainty)>? _seen;

        public int Start => start;
        public string Text => _text ??= text.Substring(start, length);
        public Slots Slots => _slots ??= Slots.Of(Head(Text), published, latestYear, withOffences: true);
        public HashSet<(NewsEventType, string?, NewsCertainty)> Seen => _seen ??= [];

        public IEnumerable<Clause> Clauses()
        {
            var conditional = false;
            foreach (var (c, cl) in StageText.Spans(blanked, start, length, StageText.ClauseEnds).Where(x => x.Length > 0))
            {
                var clause = blanked.Substring(c, cl);
                conditional = UnderCondition(conditional, clause);
                yield return new Clause(this, text, c, clause, conditional, published, latestYear);
            }
        }
    }

    private sealed class Clause(Sentence sentence, string text, int start, string blanked, bool underCondition, PartialDate? published, int? latestYear)
    {
        private Slots? _slots;
        private int? _modalEnd;
        private bool? _hasPronoun;

        public Sentence Sentence => sentence;
        public int Start => start;
        public int Length => blanked.Length;
        public string Blanked => blanked;
        public bool UnderCondition => underCondition;
        public int ModalEnd => _modalEnd ??= StageText.FirstModalEnd(blanked);
        public bool HasPronoun => _hasPronoun ??= Pronoun().IsMatch(blanked);
        public Slots Slots => _slots ??= Slots.Of(Head(text.Substring(start, blanked.Length)), published, latestYear, withOffences: false);

        /// <summary>One event a place: 不起訴 is not also 起訴, and the 起訴 of 起訴書 is none.</summary>
        public List<(NewsEventType Type, Match Match)> Triggers()
        {
            var found = NewsDigests.Triggers.SelectMany(t => t.Pattern.Matches(blanked).Take(MaxTriggers).Select(m => (t.Type, m))).OrderBy(x => x.m.Index);
            var placed = new List<(NewsEventType Type, Match Match)>();
            var end = 0;
            foreach (var trigger in found) end = Place(trigger, end, placed);
            return placed;
        }

        // The end of the place the trigger takes, or the place before it when the trigger falls inside that one.
        private int Place((NewsEventType Type, Match Match) trigger, int end, List<(NewsEventType Type, Match Match)> placed)
        {
            var (type, m) = trigger;
            if (m.Index < end) return end;
            var after = m.Index + m.Length;
            if (!(type == NewsEventType.Indictment && after < blanked.Length && blanked[after] == '書')) placed.Add(trigger);
            return after;
        }
    }

    // A condition (若…，) hedges its own clause and the clauses after it until a contrast (但, 然而 …) ends it.
    private static bool UnderCondition(bool before, string clause)
    {
        var opening = clause.AsSpan().TrimStart();
        return StartsWithAny(opening, Conditions) || (before && !StartsWithAny(opening, Contrasts));
    }

    // A real sentence is far shorter; a run-on text of millions of characters is then read once, not once per slot pattern.
    private static string Head(string s) => TextCharacters.Head(s, MaxSlotText);

    private static bool StartsWithAny(ReadOnlySpan<char> s, string[] words)
    {
        var i = 0;
        while (i < words.Length && !s.StartsWith(words[i], StringComparison.Ordinal)) i++;
        return i < words.Length;
    }

    internal static bool EndsWithAny(ReadOnlySpan<char> s, string[] words) => EndingWord(s, words) is not null;

    /// <summary>The first of the words that ends the text, in the words' order.</summary>
    internal static string? EndingWord(ReadOnlySpan<char> s, string[] words)
    {
        var i = 0;
        while (i < words.Length && !s.EndsWith(words[i], StringComparison.Ordinal)) i++;
        return i < words.Length ? words[i] : null;
    }

    private static readonly string[] Conditions = ["若", "如果", "倘若", "假如", "一旦"];
    private static readonly string[] Contrasts = ["但", "然而", "不過", "卻", "惟", "只是"];

    // 是否, 未必 and 不排除 ask rather than deny; a request to the court is REQUESTED until granted or refused. Within
    // CueWindow characters, so a clause is not rescanned per keyword.
    private static NewsCertainty Certainty(string clause, Match m, int modalEnd, bool underCondition)
    {
        var from = Math.Max(0, m.Index - CueWindow);
        var to = Math.Min(clause.Length, m.Index + m.Length + CueWindow);
        var before = clause.AsSpan(from, m.Index - from);
        var after = clause.AsSpan(m.Index + m.Length, to - m.Index - m.Length);
        var requested = !m.Value.StartsWith("聲請簡易", StringComparison.Ordinal)
            && (m.Value == "聲押" || before.Contains("聲請", StringComparison.Ordinal) || after.Contains("聲請", StringComparison.Ordinal));
        if (requested && clause.AsSpan(from, to - from).ContainsAny(Refused)) return NewsCertainty.Negated;
        var bare = WithoutPassive(before);
        if (bare.EndsWith("是否", StringComparison.Ordinal) || before.Contains("未必", StringComparison.Ordinal) || before.Contains("不排除", StringComparison.Ordinal))
            return NewsCertainty.Hedged;
        if (EndsWithAny(bare, Denials) || StageText.Negated(clause, m.Index)) return NewsCertainty.Negated;
        if (modalEnd <= m.Index || underCondition) return NewsCertainty.Hedged;
        return requested && !after.ContainsAny(Granted) ? NewsCertainty.Requested : NewsCertainty.Stated;
    }

    private static ReadOnlySpan<char> WithoutPassive(ReadOnlySpan<char> before) =>
        EndingWord(before, Passives) is { } passive ? before[..^passive.Length] : before;

    private static readonly string[] Denials = ["不予", "不得", "免予", "無須", "不准"];

    private static readonly string[] Passives = ["遭到", "遭", "被", "受"];

    private static readonly SearchValues<string> Granted = SearchValues.Create(["獲准", "裁准", "准予", "裁定羈押"], StringComparison.Ordinal);
    private static readonly SearchValues<string> Refused = SearchValues.Create(["駁回", "未獲准", "不准", "無保請回"], StringComparison.Ordinal);

    // The nearest attribution cue before the keyword, unless a contrast comes after it; without one the report says it.
    private static NewsSource Source(string blanked, int sentence, int trigger)
    {
        var from = Math.Max(sentence, trigger - CueWindow);
        var window = blanked.AsSpan(from, trigger - from);
        var (at, source) = (-1, NewsSource.Media);
        foreach (var (cue, kind) in AttributionCues) (at, source) = Nearer((at, source), (window.LastIndexOf(cue, StringComparison.Ordinal), kind));
        if (at < 0) return NewsSource.Media;
        // A denial (否認犯行，…) is the defendant's own clause, not what the report goes on to say.
        if (source == NewsSource.Defence && window[at..].IndexOfAny('，', ',') >= 0) return NewsSource.Media;
        return ContrastAfter(window, at) ? NewsSource.Media : source;
    }

    // On a tie the cue listed first stays.
    private static (int At, NewsSource Source) Nearer((int At, NewsSource Source) kept, (int At, NewsSource Source) cue) => cue.At > kept.At ? cue : kept;

    private static bool ContrastAfter(ReadOnlySpan<char> window, int at)
    {
        var i = 0;
        while (i < Contrasts.Length && window.LastIndexOf("，" + Contrasts[i], StringComparison.Ordinal) <= at) i++;
        return i < Contrasts.Length;
    }

    // Source-introducing predicates (FactBank, PARC): whose claim the event is.
    private static readonly (string Cue, NewsSource Source)[] AttributionCues =
    [
        .. new[] { "檢方指控", "檢方認定", "檢方指出", "檢方調查", "檢方查出", "起訴書指出", "起訴書", "檢調", "檢警", "警方調查", "警方指出", "警方查出",
            "調查局指出", "檢察官認定", "檢察官指出", "據檢方", "據警方" }.Select(c => (c, NewsSource.Investigators)),
        .. new[] { "判決指出", "判決書", "判決認定", "法院認定", "法院指出", "法院審理", "合議庭", "法官認為" }.Select(c => (c, NewsSource.Court)),
        .. new[] { "否認", "堅稱", "辯稱", "喊冤", "律師表示", "律師指出" }.Select(c => (c, NewsSource.Defence)),
        .. new[] { "據了解", "據悉", "據報", "據傳", "傳出", "消息指出", "知情人士" }.Select(c => (c, NewsSource.UnnamedSource)),
    ];

    private static readonly (NewsEventType Type, Regex Pattern)[] Triggers =
    [
        (NewsEventType.Investigation, InvestigationPattern()), (NewsEventType.Search, SearchPattern()), (NewsEventType.Questioning, QuestioningPattern()),
        (NewsEventType.Arrest, ArrestPattern()), (NewsEventType.Referral, ReferralPattern()), (NewsEventType.Bail, BailPattern()),
        (NewsEventType.Detention, DetentionPattern()), (NewsEventType.AssetRestraint, AssetRestraintPattern()),
        (NewsEventType.NonIndictment, StagePatterns.Dismissal()), (NewsEventType.Indictment, IndictmentPattern()),
        (NewsEventType.Indictment, StagePatterns.Indictment()), (NewsEventType.Acquittal, AcquittalPattern()),
        (NewsEventType.Conviction, StagePatterns.Conviction()), (NewsEventType.Conviction, StagePatterns.Final()),
        (NewsEventType.Acquittal, StagePatterns.Acquittal()),
        (NewsEventType.Appeal, AppealPattern()), (NewsEventType.Confiscation, ConfiscationPattern()), (NewsEventType.Fine, FinePattern()),
        (NewsEventType.RegulatoryPenalty, RegulatoryPattern()), (NewsEventType.WantedNotice, WantedPattern()), (NewsEventType.Extradition, ExtraditionPattern()),
    ];

    // An official, witness or victim (檢察官陳志強起訴王明) is the actor only when nobody else is.
    private static Mention? Actor(List<Mention> mentions, int sentence, int clause, int clauseLength, int trigger, bool pronoun) =>
        Actor(mentions, sentence, clause, clauseLength, trigger, pronoun, skipBystanders: true)
        ?? Actor(mentions, sentence, clause, clauseLength, trigger, pronoun, skipBystanders: false);

    private static Mention? Actor(List<Mention> mentions, int sentence, int clause, int clauseLength, int trigger, bool pronoun, bool skipBystanders)
    {
        // The last counted mention of the clause before the trigger, else the first at or after it.
        var first = FirstAtOrAfter(mentions, clause);
        var end = clause + clauseLength;
        var at = NextCounted(mentions, first, end, skipBystanders);
        Mention? before = null;
        while (at >= 0 && mentions[at].At < trigger)
        {
            before = mentions[at];
            at = NextCounted(mentions, at + 1, end, skipBystanders);
        }
        if ((before ?? (at >= 0 ? mentions[at] : null)) is { } inClause) return inClause;
        var earlier = PreviousCounted(mentions, first - 1, skipBystanders) is var k and >= 0 ? mentions[k] : null;
        return pronoun ? earlier : earlier is { } e && e.At >= sentence ? e : null;
    }

    private static bool Counts(Mention m, bool skipBystanders) => !(skipBystanders && m.Role is { } role && Bystanders.Contains(role.TrimStart('前')));

    // The index of the first counted mention from i that starts before end, or -1.
    private static int NextCounted(List<Mention> mentions, int i, int end, bool skipBystanders)
    {
        while (i < mentions.Count && mentions[i].At < end && !Counts(mentions[i], skipBystanders)) i++;
        return i < mentions.Count && mentions[i].At < end ? i : -1;
    }

    private static int PreviousCounted(List<Mention> mentions, int i, bool skipBystanders)
    {
        while (i >= 0 && !Counts(mentions[i], skipBystanders)) i--;
        return i;
    }

    private static int FirstAtOrAfter(List<Mention> mentions, int at)
    {
        int lo = 0, hi = mentions.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            (lo, hi) = mentions[mid].At < at ? (mid + 1, hi) : (lo, mid);
        }
        return lo;
    }

    private static readonly HashSet<string> Bystanders = new(["主任檢察官", "檢察官", "審判長", "法官", "律師", "辯護人", "警員", "員警", "警官", "證人", "告訴人", "被害人"], StringComparer.Ordinal);

    private sealed record Slots(string? Date, PartialDate? DateValue, string? Agency, string? Amount, string? Penalty, string? RequestedPenalty,
        bool Final, IReadOnlyList<string> Offences, IReadOnlyList<string> Categories)
    {
        public static Slots Of(string text, PartialDate? published, int? latestYear, bool withOffences)
        {
            var date = DatePattern().Matches(text).Take(MaxDates).FirstOrDefault(m => !IsTerm(text, m))?.Value;
            // 求處有期徒刑10年 is the prosecutor's request, not the sentence.
            var sentenced = RequestedPenaltyPattern().Replace(text, m => TextSpacing.Blank(m.Length));
            var penalties = PenaltyPattern().Matches(sentenced).Take(5).Select(Years).Distinct(StringComparer.Ordinal).ToList();
            var offences = withOffences ? NewsDigests.Offences(text) : [];
            return new(date, ResolveDate(date, published, latestYear), Value(AgencyPattern().Match(text)), Value(AmountPattern().Match(text)),
                penalties.Count > 0 ? string.Join("，", penalties) : null,
                RequestedPenaltyPattern().Match(text) is { Success: true } r ? Years(r) : null,
                FinalPattern().IsMatch(text) && !NotFinalPattern().IsMatch(text),
                offences.Select(o => o.Word).ToList(), offences.Select(o => o.Category).OfType<string>().Distinct(StringComparer.Ordinal).ToList());
        }

        // 有期徒刑3年6月, 拘役30日, 羈押2月: a term, not a date.
        private static bool IsTerm(string text, Match m)
        {
            var before = text.AsSpan(0, m.Index);
            if (before.Length >= 2 && before[^1] == '年' && char.IsAsciiDigit(before[^2])) return true; // the text is read folded: no full-width digit
            return EndsWithAny(before, TermWords);
        }

        private static readonly string[] TermWords =
            ["徒刑", "拘役", "羈押", "收押", "延押", "緩刑", "褫奪公權", "判處", "判刑", "求刑", "求處", "為期", "長達"];

        private static string? Value(Match m) => m.Success ? m.Value : null;

        private static string Years(Match m) => m.Groups["years"].Success ? m.Groups["years"].Value : m.Value;
    }

    // A shorter word inside a longer one found (吸金 in 違法吸金) is not counted again.
    private static List<(string Word, string? Category)> Offences(string sentence)
    {
        sentence = WithoutInnocentCompounds(sentence);
        var covered = new bool[sentence.Length];
        // Every word covers its places in the table's order, before the found ones are ordered by place.
        return OffenceWords.Select(w => (At: Cover(sentence, w.Word, covered), w.Word, w.Category)).Where(f => f.At >= 0)
            .DistinctBy(f => f.Word, StringComparer.Ordinal).OrderBy(f => f.At).Take(MaxOffences).Select(f => (f.Word, f.Category)).ToList();
    }

    private static int Cover(string sentence, string word, bool[] covered)
    {
        var first = -1;
        for (var at = sentence.IndexOf(word, StringComparison.Ordinal); at >= 0; at = sentence.IndexOf(word, at + word.Length, StringComparison.Ordinal))
            first = Claim(covered, at, word.Length) && first < 0 ? at : first;
        return first;
    }

    // A place already covered by a longer word is not claimed again.
    private static bool Claim(bool[] covered, int at, int length)
    {
        var place = covered.AsSpan(at, length);
        if (place.Contains(true)) return false;
        place.Fill(true);
        return true;
    }

    // Blanked, same length, before OffenceWords match, so places in the text stay where they were.
    private static readonly (string Phrase, string Blank)[] InnocentCompounds =
        [.. new[] { "企圖利用", "意圖利用", "自行車手", "賽車手", "情緒勒索", "道德綁架" }.Select(p => (p, TextSpacing.Blank(p.Length)))];

    // Replace returns the same string where the phrase is absent.
    internal static string WithoutInnocentCompounds(string text)
    {
        foreach (var (phrase, blank) in InnocentCompounds) text = text.Replace(phrase, blank, StringComparison.Ordinal);
        return text;
    }

    // FATF categories and 洗錢防制法第 3 條 predicates; null: no predicate by itself. Article 22 ② reads the same table.
    internal static readonly (string Word, string? Category)[] OffenceWords = new (string, string?)[]
    {
        ("違反證券交易法", "MARKET_ABUSE"), ("違反期貨交易法", "MARKET_ABUSE"), ("操縱股價", "MARKET_ABUSE"), ("內線交易", "MARKET_ABUSE"), ("炒股", "MARKET_ABUSE"),
        ("違反洗錢防制法", "MONEY_LAUNDERING"), ("洗錢", "MONEY_LAUNDERING"),
        ("詐欺", "FRAUD"), ("詐騙", "FRAUD"), ("詐貸", "FRAUD"), ("車手", "FRAUD"), ("人頭帳戶", "FRAUD"),
        ("違反銀行法", "FINANCIAL_CRIME"), ("地下匯兌", "FINANCIAL_CRIME"), ("地下通匯", "FINANCIAL_CRIME"), ("違法吸金", "FINANCIAL_CRIME"), ("吸金", "FINANCIAL_CRIME"),
        ("違反稅捐稽徵法", "TAX_EVASION"), ("逃漏稅", "TAX_EVASION"), ("逃稅", "TAX_EVASION"),
        ("違反商業會計法", "FORGERY"), ("偽造有價證券", "FORGERY"), ("偽造文書", "FORGERY"),
        ("偽造貨幣", "COUNTERFEITING"), ("偽鈔", "COUNTERFEITING"), ("仿冒", "COUNTERFEITING"), ("盜版", "COUNTERFEITING"), ("侵害商標", "COUNTERFEITING"),
        ("違反著作權法", "COUNTERFEITING"),
        ("背信", "BREACH_OF_TRUST"), ("侵占", "BREACH_OF_TRUST"), ("掏空", "BREACH_OF_TRUST"),
        ("貪污", "CORRUPTION"), ("貪汙", "CORRUPTION"), ("圖利", "CORRUPTION"), ("收賄", "BRIBERY"), ("受賄", "BRIBERY"), ("行賄", "BRIBERY"), ("賄賂", "BRIBERY"),
        ("販毒", "DRUG_TRAFFICKING"), ("運毒", "DRUG_TRAFFICKING"), ("毒品", "DRUG_TRAFFICKING"),
        ("走私", "SMUGGLING"), ("人口販運", "HUMAN_TRAFFICKING"), ("偷渡", "HUMAN_TRAFFICKING"), ("組織犯罪", "ORGANISED_CRIME"),
        ("資恐", "TERRORISM"), ("恐怖攻擊", "TERRORISM"), ("恐怖組織", "TERRORISM"),
        ("違反槍砲", "ARMS_TRAFFICKING"), ("槍械", "ARMS_TRAFFICKING"),
        ("擄人勒贖", "VIOLENT_CRIME"), ("綁架", "VIOLENT_CRIME"), ("殺人", "VIOLENT_CRIME"), ("強盜", "VIOLENT_CRIME"),
        ("竊盜", "THEFT"), ("搶奪", "THEFT"), ("贓物", "THEFT"), ("恐嚇取財", "EXTORTION"), ("恐嚇得利", "EXTORTION"), ("勒索", "EXTORTION"),
        ("妨害性自主", "SEXUAL_OFFENCE"), ("性剝削", "SEXUAL_OFFENCE"),
        ("盜採", "ENVIRONMENTAL_CRIME"), ("非法傾倒", "ENVIRONMENTAL_CRIME"), ("違反公司法", "CORPORATE_CRIME"),
        ("公共危險", null), ("賭博", null), ("傷害", null), ("恐嚇", null), ("妨害自由", null),
    }.OrderByDescending(w => w.Item1.Length).ToArray();

    // Against the publication date (HeidelTime's news strategy). With no bound the year is taken as written: the wall
    // clock would make the same text read differently by the day it is run.
    private static PartialDate? ResolveDate(string? raw, PartialDate? published, int? latestYear)
    {
        if (raw is null) return null;
        var t = raw.Replace('（', '(').Replace('）', ')'); // the text is read folded: its digits are ASCII
        if (AbsoluteDate().Match(t) is { Success: true } a) return AbsoluteDay(a, latestYear);
        if (published is not { } p || p.Year < 1800) return null;
        if (MonthDay().Match(t) is { Success: true } md) return MonthDayBefore(md, p);
        if (DayOfMonth().Match(t) is { Success: true } dm && p is { Month: { } m0, Day: { } d0 })
        {
            var day = Number(dm.Groups["d"]);
            var month = new DateOnly(p.Year, m0, 1);
            return LatestMonthWith(day > d0 ? month.AddMonths(-1) : month, day);
        }
        return RelativeDay(t, p) ?? RelativeYearOrMonth(t, p);
    }

    private static PartialDate? AbsoluteDay(Match a, int? latestYear)
    {
        var year = Number(a.Groups["y"]);
        if (a.Groups["roc"].Success || year < PartialDate.FirstGregorianYear) year += 1911;
        return latestYear is not { } latest || year <= latest + 1 ? Day(year, Number(a.Groups["m"]), a.Groups["d"].Success ? Number(a.Groups["d"]) : null) : null;
    }

    private static PartialDate? MonthDayBefore(Match md, PartialDate p)
    {
        var month = Number(md.Groups["m"]);
        int? day = md.Groups["d"].Success ? Number(md.Groups["d"]) : null;
        if (md.Groups["rel"].Success) return Day(md.Groups["rel"].Value == "去" ? p.Year - 1 : p.Year, month, day);
        var year = p.Month is { } pm && (month > pm || month == pm && day > (p.Day ?? 31)) ? p.Year - 1 : p.Year;
        return LatestYearWith(year, month, day);
    }

    private static PartialDate? RelativeDay(string t, PartialDate p)
    {
        if (p is not { Month: { } mm, Day: { } dd }) return null;
        var today = new DateOnly(p.Year, mm, dd);
        DateOnly? back = t switch { "昨天" or "昨日" => today.AddDays(-1), "今天" or "今日" => today, "前天" or "前日" => today.AddDays(-2), _ => null };
        return back is { } b ? new PartialDate(b.Year, b.Month, b.Day) : null;
    }

    private static PartialDate? RelativeYearOrMonth(string t, PartialDate p) => t switch
    {
        "去年" => new PartialDate(p.Year - 1),
        "今年" => new PartialDate(p.Year),
        "上月" when p.Month is { } um => um == 1 ? new PartialDate(p.Year - 1, 12) : new PartialDate(p.Year, um - 1),
        "本月" when p.Month is { } bm => new PartialDate(p.Year, bm),
        _ => null,
    };

    private static int Number(Group g) => int.Parse(g.Value, NumberStyles.None, CultureInfo.InvariantCulture);

    // 2月29日 goes back to the last leap year.
    private static PartialDate? LatestYearWith(int year, int month, int? day)
    {
        PartialDate? found = null;
        for (var back = 0; back < 8 && found is null; back++) found = Day(year - back, month, day);
        return found;
    }

    // 31日 published on 1 March is 31 January.
    private static PartialDate? LatestMonthWith(DateOnly month, int day)
    {
        PartialDate? found = null;
        for (var back = 0; back < 3 && found is null; back++, month = month.AddMonths(-1)) found = Day(month.Year, month.Month, day);
        return found;
    }

    private static PartialDate? Day(int year, int month, int? day) =>
        month is < 1 or > 12 || year is < 1800 or > 9999 ? null
        : day is null ? new PartialDate(year, month)
        : day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new PartialDate(year, month, day) : null;

    // [0-9], not \d (the date is read half-width): extraction-and-normalization.md#text-cleaning.
    [GeneratedRegex(@"^(?<roc>民國)?(?<y>[0-9]{2,4})年(?<m>[0-9]{1,2})月(?:(?<d>[0-9]{1,2})日)?$")]
    private static partial Regex AbsoluteDate();

    [GeneratedRegex(@"^(?:(?<rel>去|今)年)?(?<m>[0-9]{1,2})月(?:(?<d>[0-9]{1,2})日)?$")]
    private static partial Regex MonthDay();

    [GeneratedRegex(@"^(?:[昨今前]\()?(?<d>[0-9]{1,2})\)?日$")]
    private static partial Regex DayOfMonth();

    private static string Quote(string sentence)
    {
        var s = sentence.Trim();
        return s.Length <= MaxQuote ? s : TextCharacters.Head(s, MaxQuote) + "…";
    }

    [GeneratedRegex("偵辦|偵查(?![隊佐庭員])|調查(?![局處站官員])|立案")]
    private static partial Regex InvestigationPattern();

    [GeneratedRegex("搜索|搜查")]
    private static partial Regex SearchPattern();

    [GeneratedRegex("約談|傳喚|訊問|複訊|到案說明|通知到案")]
    private static partial Regex QuestioningPattern();

    [GeneratedRegex("逮捕|逕行拘提|拘提|拘捕|緝獲|緝捕|落網")]
    private static partial Regex ArrestPattern();

    [GeneratedRegex("移送|函送|送辦")]
    private static partial Regex ReferralPattern();

    // Listed before detention: 停止羈押 and 撤銷羈押 end a detention.
    [GeneratedRegex("交保|具保|責付|限制出境|限制出海|限制住居|停止羈押|撤銷羈押|獲釋|釋放|假釋|無保請回")]
    private static partial Regex BailPattern();

    [GeneratedRegex("羈押|收押|聲押|延押")]
    private static partial Regex DetentionPattern();

    [GeneratedRegex("扣押|查扣|凍結|查封|禁止處分|警示帳戶|圈存")]
    private static partial Regex AssetRestraintPattern();

    [GeneratedRegex("提起公訴|聲請簡易判決處刑")]
    private static partial Regex IndictmentPattern();

    [GeneratedRegex("獲判無罪|判無罪|無罪確定|無罪定讞")]
    private static partial Regex AcquittalPattern();

    // 可上訴 and 得上訴 say a ruling can still be appealed, not that anyone appealed; 不得上訴 stays, as a negated appeal.
    [GeneratedRegex("非常上訴|(?<!可|(?<!不)得|可提起|(?<!不)得提起)(?:提起)?上訴|(?<!可|(?<!不)得)抗告|聲請再審|發回更審|更[一二三四五]審")]
    private static partial Regex AppealPattern();

    [GeneratedRegex("沒收|追徵|追繳")]
    private static partial Regex ConfiscationPattern();

    // 罰金 is the criminal court's; 易科罰金 converts a prison term and is no fine of its own.
    [GeneratedRegex("(?<!易科)罰金|罰款")]
    private static partial Regex FinePattern();

    // 罰鍰 and the like are a regulator's or an exchange's, not a court's.
    [GeneratedRegex("罰鍰|裁罰|核處|糾正|違約金|過怠金|停止買賣|停業|解除[^，,]{0,6}職務|撤銷[^，,]{0,4}許可")]
    private static partial Regex RegulatoryPattern();

    [GeneratedRegex("通緝")]
    private static partial Regex WantedPattern();

    [GeneratedRegex("引渡|遣返|遣送|押解回[臺台]|解送回[臺台]")]
    private static partial Regex ExtraditionPattern();

    [GeneratedRegex("(?<!其)他(?![們人])|她(?!們)|該男|該女|渠(?!道)|(?<![尤極])其(?![他中餘實後次])")]
    private static partial Regex Pronoun();

    // Non-backtracking, as AmountPattern: a long digit run with no 年, 月 or 日 (for an amount no 元) is read once, not once
    // from every digit in it.
    [GeneratedRegex(@"(?:民國)?\d{2,4}年\d{1,2}月(?:\d{1,2}日)?|(?:去|今)年\d{1,2}月(?:\d{1,2}日)?|\d{1,2}月(?:\d{1,2}日)?|[昨今前][（(]\d{1,2}[）)]日|\d{1,2}日|昨天|昨日|今天|今日|前天|前日|日前|去年|今年|上月|本月|上週", RegexOptions.NonBacktracking)]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"\p{IsCJKUnifiedIdeographs}{2}(?:地方檢察署|地檢署|地方法院|地院|分局|地檢)|法務部調查局|\p{IsCJKUnifiedIdeographs}{2}市?調查[處站]|洗錢防制處|最高法院|最高檢察署|最高檢|[臺台]灣高等(?:法院|檢察署)|高等法院|高院|高檢署|智慧財產及商業法院|調查局|刑事警察局|刑事局|廉政署|金融監督管理委員會|金管會|證期局|銀行局|保險局|檢查局|證交所|櫃買中心|海巡署|移民署|國稅局|法務部|新北檢|(?:[北士桃竹苗中彰投雲嘉南雄橋屏宜花東基澎金]檢|北院)(?![方察舉查驗測討視])")]
    private static partial Regex AgencyPattern();

    [GeneratedRegex(@"(?:逾|超過|近|約|高達|上看)?(?:新[台臺]幣|台幣|NT\$|美金|美元|人民幣|港幣|日圓)?[\d,.一二三四五六七八九十兩百千]+(?:多|餘)?[萬億]*(?:多|餘)?(?:美元|元)", RegexOptions.NonBacktracking)]
    private static partial Regex AmountPattern();

    // 判處3年 keeps only 3年 (group years): non-backtracking takes no lookbehind.
    [GeneratedRegex(@"有期徒刑[\d一二三四五六七八九十兩]+年(?:[\d一二三四五六七八九十兩]+個?月)?|(?:判處|判刑)(?<years>[\d一二三四五六七八九十兩]+年(?:[\d一二三四五六七八九十兩]+個?月)?)|無期徒刑|死刑|拘役[\d一二三四五六七八九十兩]+日|緩刑[\d一二三四五六七八九十兩]+年|併科罰金(?:新[台臺]幣)?[\d,.一二三四五六七八九十兩百千萬億]+元|得易科罰金|易科罰金|褫奪公權[\d一二三四五六七八九十兩]+年", RegexOptions.NonBacktracking)]
    private static partial Regex PenaltyPattern();

    // 求刑 is what the prosecutor asks, not a sentence; 各 asks the same term of each defendant (求處各5年, 求刑有期徒刑各5年).
    [GeneratedRegex(@"(?:具體)?求(?:刑|處)各?(?:有期徒刑)?各?(?<years>[\d一二三四五六七八九十兩]+年(?:[\d一二三四五六七八九十兩]+個?月)?)|求處無期徒刑|求處死刑", RegexOptions.NonBacktracking)]
    private static partial Regex RequestedPenaltyPattern();

    [GeneratedRegex("判決確定|定讞|全案確定|確定在案")]
    private static partial Regex FinalPattern();

    [GeneratedRegex("可上訴|得上訴|可提起上訴|未定讞|未確定")]
    private static partial Regex NotFinalPattern();

}
