using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal static partial class OwnerForms
{
    public const char Named = '\uE000', NameGoesOn = '\uE001', Bystander = '\uE002', Unsettled = '\uE003', Procedure = '\uE004';

    private const string Rest = "[^\uE000\uE003，,]{0,60}";
    private const string Person = "(?>\uE000\uE001*(?:（[^（）\uE000\uE003]{0,30}）)?)";
    public const string Joined = "(?:以及|[、及與和])";
    private const string OfHisCase = "羈押|收押|聲押|延押|交保|具保|聲請|$";
    private const string SomethingElseOfHis = $"(?:\uE003|[的之名](?!{OfHisCase})|妻|夫|子女|父|母|兄|弟|姊|妹|{SentenceWords.RelationWords})";
    private const string Listed = $"(?<who>{Person}(?:{Joined}(?:{Person}|\uE003+|[\\p{{IsCJKUnifiedIdeographs}}-[的之]]{{2,3}}?))*)(?:等(?:犯罪|\uE003)*)?";
    private const string Whom = $"{Listed}(?!{SomethingElseOfHis})(?:的(?={OfHisCase}))?";
    private const string Undergone = "(?:涉[嫌犯]|接受|[各均皆]?[併並](?:科|處(?![理分置]))|(?<!公司|集團|銀行|帳戶|資產|財產|辦公室)[遭被獲經])";
    private const string Sum = @"(?:新?[臺台]幣|人民幣)?[\d,.一兩二三四五六七八九十百千萬億]+元";
    private const string Paid = $"以?{Sum}";
    private const string Authority = $"(?:{EventWords.CourtWords}|檢察官|檢方|檢警|檢調|警方|\\p{{IsCJKUnifiedIdeographs}}{{2}}地檢署)";
    private const string Acting = "(?:向法院|裁定|諭知|諭令|改判|判決|聲請|駁回|依法|准予|許可|不予|獲准|停止|撤銷|當庭|仍|改){0,3}";
    private const string Opening = $@"(?:並且|並|且|而後|隨後|其後|嗣後|隨即|旋即|另|再|後|又|也|亦|仍|已|均|嗣|全案|(?:訊問?|開庭|複訊|審理)後|(?>[於在]?(?:[\d民國昨今同次翌隔前去上本年月日天（）()]|當(?!庭)){{1,16}})|[一二三更]{{1,2}}審){{0,3}}";
    private const string NobodyNamed = $"(?:$|[^\\p{{L}}\\p{{Co}}]|禁見|[有無]期徒刑|拘役|死刑|求刑|在案|確定|獲准|法辦|偵辦|地檢|{Authority})";
    private const string Pronoun = "(?<!其)他(?![們人])|她(?!們)|該男|該女|渠(?!道)|(?<![尤極])其(?![他中餘實後次])";

    private const string TheirFirm = "[甲乙丙丁戊](?:公司|工?廠|商?行|商?店|集團|企業社?|診所|事務所)(?:前|副|實際|登記|名義|現任){0,2}(?:廠長|店長|老闆|股東|員工|職員)?\uE000";

    private const string Unnamed = $"共同被告|被告(?!知)|(?<!涉)嫌犯|犯嫌|嫌疑人|主嫌|(?![甲乙丙丁戊]案|{TheirFirm})(?:{NewsClause.AnotherPersonWords})|{SentenceWords.RelationWords}";

    private const string Related = "夫[婦妻]|父[子女]|母[子女]|兄[弟妹]|[姊姐][妹弟]";
    public const string NameLetter = "[\\p{IsCJKUnifiedIdeographs}-[的之其不未免無非沒否拒毋停暫緩撤駁擬將若待盼望請求應可能恐須需或疑]]";
    public const string ByFamilyName = $"[\\p{{IsCJKUnifiedIdeographs}}-[同本百異异外貴贵改]]姓(?:(?<title>\uE003{{2}})|{NameLetter}{{2}})";
    private const string UnreadName = "[\\p{IsCJKUnifiedIdeographs}-[的之]]{2,3}?";
    private static readonly string Title = $"(?:{IdentifierItem.OccupationAlternatives}|同[夥伙]|共犯)[-—－:：]{{0,3}}";

    private static readonly Regex Jointly = new($"^(?:[^\uE000-\uE003]*[，,])?(?:(?:{Authority}|\\p{{IsCJKUnifiedIdeographs}}{{0,8}}(?:檢察院|檢察機關|公安機關))(?:判決|認定|認為|審理)?(?:依法)?(?:以涉嫌[^\uE000-\uE003，,]{{1,20}}罪[名嫌]?)?(?:裁定|裁准|諭知|已)?(?<to>對)?)?(?<one>(?:{Title})?{Person}|{Title}{UnreadName}|{ByFamilyName}|(?<bare>{UnreadName}))(?:[，,]?(?:{Joined}|跟)(?<one>(?:{Title})?(?:{Person}|{ByFamilyName}|{UnreadName})))+(?:等(?:[\\d一二兩三四五六七八九十]*人|(?:犯罪|\uE003)+)?)?"
        + $"(?:(?:因為?|涉嫌?|犯|違反)(?:(?!{EventWords.OtherCaseWords})[^\uE000-\uE003，,]){{1,40}}(?=.*[都均皆]))?[，,]?(?<all>(?:{Related})?[\\d一二兩三四五六七八九十名]*\uE003*人?)?(?<each>[都均皆])?(?:[一二三更]{{1,2}}審)?(?:[遭被獲經]{Authority}?)?(?:依法|裁定|裁准|批准|決定|執行)*[重輕]?$");

    public const string SomebodyOpen = $"(?:{Unnamed}|{NewsClause.SomePeopleWords})(?!\uE000)|{Pronoun}";

    [GeneratedRegex(SomebodyOpen)]
    public static partial Regex Unread();

    [GeneratedRegex($"{Unnamed}|[甲乙丙丁戊]案|{Pronoun}|[，,][另有0-9]{{0,3}}{NewsClause.SomePeopleWords}|[，,][^，,]*{EventWords.OtherCaseWords}")]
    public static partial Regex SomebodyElse();

    public static bool SentencesAll(string before, string written)
    {
        if (Jointly.Match(before) is not { Success: true } roster) return false;
        int? CountIn(Capture part) => AllOfThem().Match(written.Substring(part.Index, part.Length)).Groups["count"] is { Success: true } said ? ChineseNumerals.Parse(said.Value) : null;
        if (roster.Groups["title"].Captures.Any(t => CountIn(t) is not null)) return false;
        if (!roster.Groups["each"].Success && !roster.Groups["to"].Success && CountIn(roster.Groups["all"]) is null) return false;
        var surelyPeople = roster.Groups["to"].Success || !roster.Groups["bare"].Success;
        if (roster.Groups["all"] is not { Length: > 0 } all) return surelyPeople;
        if (AllOfThem().Match(written.Substring(all.Index, all.Length)) is not { Success: true } told) return false;
        int? pair = told.Groups["pair"].Success ? 2 : null;
        var count = CountIn(all) ?? pair;
        return count is null ? surelyPeople : count >= roster.Groups["one"].Captures.Count;
    }

    [GeneratedRegex($"^(?<pair>{Related})?(?:(?<count>[\\d一二兩三四五六七八九十]+)名?(?:被告人?|人)|被告人?)?$")]
    private static partial Regex AllOfThem();

    [GeneratedRegex(EventWords.OtherCaseWords)]
    public static partial Regex OtherCase();

    [GeneratedRegex($"{EventWords.OtherCaseWords}|至[於于]|另[一外]|(?<![本全該此同到歸在]|(?<!另)涉)案(?![發情經由])")]
    public static partial Regex NotSurelyThisCase();

    [GeneratedRegex($@"^(?>[，,、\s]|[本全該此同]案(?:另一場)?|至[於于](?=[^，,]*[本全該此同]案)|(?:偵辦|審理)的(?=[本全該此同]案)|{Paid}|{Authority}|[有無]?(?:羈押之?必要|逃亡之虞|串證之虞)|(?:坦承|否認)(?:犯行|犯罪)|(?:犯罪)?嫌疑重大|情節(?:尚?非)?重大|犯後態度|到案|說明|庭訊|開庭|出庭|訊問|複訊|偵訊|審理|審酌|考量|搜索住處|地院|地檢署|部分|裁定|諭[知令]|當庭|獲准|准予|駁回|禁見|認為|認定|表示|不服|隨[後即]|[\d昨今前年月日時晚上下午天的經由於于後復仍改並且但因])*$")]
    public static partial Regex SameMatter();

    [GeneratedRegex(@"\uE000\uE001*(?=\p{L}{0,8}?(?:表示|指出|說明|強調|認為|透露|指稱|宣布|指控|批評|質疑|呼籲))")]
    public static partial Regex Speaker();

    [GeneratedRegex($"^[^\uE000\uE003，,遭被獲有]{{0,30}}{Whom}")]
    public static partial Regex Object();

    private const string OfTheSentence = $"(?:[\\d二兩三四五六七八九十]+人|[各均皆都應處]|等人|（下稱[^（）]{{1,10}}）|分別|執行|合併|[因涉犯依以]{{1,2}}(?:(?!{SomethingElseOfHis})[^，,]){{0,20}}罪[名嫌刑]?)*";
    private const string Punishment = @"(?:[，,]|$|有期|無期|徒刑|拘役|死刑|重刑|緩刑|免刑|刑期|罰金|定讞|確定|入獄|[\d一二兩三四五六七八九十]+(?:年|個?月|日|天))";

    [GeneratedRegex($"^[^\uE000\uE003，,遭被獲有]{{0,30}}{Listed}(?:\uE003+(?=[各均皆]))?{OfTheSentence}{Punishment}")]
    public static partial Regex Sentenced();

    [GeneratedRegex("(?:(?<anew>[改判])[^，,]{0,12}?)?(?<each>[各均皆])?[併並](?:科|(?<laid>處))$")]
    public static partial Regex AddedPenalty();

    [GeneratedRegex($"(?:求[刑處]|{NewsClause.ProposalWords}[^，,]{{0,30}}處(?![理分置]))[^，,]*[，,]\\s*$")]
    public static partial Regex Demanded();

    [GeneratedRegex($"(?<!(?:依|准|因|應|駁回)[^，,。；]{{0,8}})(?:{NewsClause.ProposalWords}|聲請|上訴請|盼|希望|期待|呼籲|爭取)[^，,。；]{{0,20}}撤銷(?![^，,。；]*有理由)[^，,。；]{{0,20}}[，,]\\s*(?:並|而)?$")]
    public static partial Regex AskedToOverturn();

    [GeneratedRegex(@"\G[^\S\r\n]*(?:(?:股份|無限|兩合)?(?:有限)?(?:責任)?公司|企業社|商行|工作室|診所|(?:律師|會計師|建築師)?事務所)")]
    public static partial Regex NamesFirm();

    [GeneratedRegex($"{Person}(?:{Joined}|跟|等(?![候待]))|(?:{Joined}|跟)\uE000")]
    public static partial Regex Several();

    [GeneratedRegex($@"^(?:[\d一二兩三四五六七八九十年個月日天]|[有無]期|徒刑|拘役|緩刑|定讞|確定)*[，,]\s*\uE004(?:{Sum}|[\d一二兩三四五六七八九十百千]+[萬億])\s*$")]
    public static partial Regex BareFine();

    [GeneratedRegex($"^(?:[改宣獲]判|判[決處]?|諭知|宣告)(?:原審|[一二]審)?(?:上訴人)?即?(?:被告人?)?{Listed}(?:無罪|[有無]期|死刑|拘役|罰金|[\\d一二兩三四五六七八九十])")]
    public static partial Regex Ruled();

    private const string NotHarmed = "(?<!(?:詐騙|騙取|騙走|恐嚇|勒索|毆打|傷害|殺害|性侵|[砍刺毆]傷)(?:[\uE000\uE003][\uE001\uE003]*(?:（[^（）]{0,30}）)?(?:以及|[、及與和跟]))*)";

    [GeneratedRegex($"{NotHarmed}{Whom}{Rest}$")]
    public static partial Regex Subject();

    [GeneratedRegex($"(?:{Whom}{Rest}{Undergone}|(?:[裁諭][定准知令]|命|判處?|駁回|對|將){Whom}){Rest}$")]
    public static partial Regex Affected();

    [GeneratedRegex($"^{Opening}(?:(?:{EventWords.SameDayWords})?{EventWords.DeliveredWords}\uE004{NobodyNamed}|(?:[因於在依由從自]{Rest})?{Undergone}{Rest}\uE004|(?:[因於依以經由]{Rest}|{Authority}?{Opening}{Acting})(?:{Paid}{Acting}\uE004|\uE004{NobodyNamed})|經?{EventWords.ProsecutorsApprove}\uE004$)")]
    public static partial Regex Subjectless();

    [GeneratedRegex($@"^\s*{Authority}{Opening}{Acting}\uE004(?:公司|辦公室|帳戶|資產|財產)?$")]
    public static partial Regex Impersonal();
}
