using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal static partial class OwnerForms
{
    public const char Named = '\uE000', NameGoesOn = '\uE001', Bystander = '\uE002', Unsettled = '\uE003', Procedure = '\uE004';

    private const string Rest = "[^\uE000\uE003，,]{0,60}";
    private const string Person = "(?>\uE000\uE001*(?:（[^（）\uE000\uE003]{0,30}）)?)";
    private const string Joined = "(?:以及|[、及與和])";
    private const string OfHisCase = "羈押|收押|聲押|延押|交保|具保|聲請|$";
    private const string SomethingElseOfHis = $"(?:\uE003|[的之名](?!{OfHisCase})|妻|夫|子女|父|母|兄|弟|姊|妹|{SentenceWords.RelationWords})";
    private const string Whom = $"(?<who>{Person}(?:{Joined}(?:{Person}|\uE003+|\\p{{IsCJKUnifiedIdeographs}}{{2,4}}?))*)(?:等\uE003*)?(?!{SomethingElseOfHis})(?:的(?={OfHisCase}))?";
    private const string Undergone = "(?:涉[嫌犯]|接受|[併並]科|(?<!公司|集團|銀行|帳戶|資產|財產|辦公室)[遭被獲經])";
    private const string Paid = @"以?(?:新?[臺台]幣)?[\d,.一兩二三四五六七八九十百千萬億]+元";
    private const string Authority = $"(?:{EventWords.CourtWords}|檢察官|檢方|檢警|檢調|警方|\\p{{IsCJKUnifiedIdeographs}}{{2}}地檢署)";
    private const string Acting = "(?:向法院|裁定|諭知|諭令|改判|判決|聲請|駁回|依法|准予|許可|不予|獲准|停止|撤銷){0,3}";
    private const string Opening = @"(?:並且|並|且|而後|隨後|其後|嗣後|隨即|旋即|另|再|後|又|也|亦|仍|已|均|嗣|全案|[於在]?[\d民國昨今前去上本年月日天（）()]{1,16}|[一二三更]{1,2}審){0,3}";
    private const string NobodyNamed = $"(?:$|[^\\p{{L}}\\p{{Co}}]|禁見|[有無]期徒刑|拘役|死刑|求刑|在案|確定|獲准|法辦|偵辦|地檢|{Authority})";
    private const string Pronoun = "(?<!其)他(?![們人])|她(?!們)|該男|該女|渠(?!道)|(?<![尤極])其(?![他中餘實後次])";

    private const string Unnamed = $"共同被告|被告(?!知)|(?<!涉)嫌犯|犯嫌|嫌疑人|主嫌|{NewsClause.AnotherPersonWords}|{SentenceWords.RelationWords}";

    [GeneratedRegex($"(?:{Unnamed}|{NewsClause.SomePeopleWords})(?!\uE000)|{Pronoun}")]
    public static partial Regex Unread();

    [GeneratedRegex($"{Unnamed}|{Pronoun}|[，,][另有0-9]{{0,3}}{NewsClause.SomePeopleWords}")]
    public static partial Regex SomebodyElse();

    [GeneratedRegex(@"\uE000\uE001*(?=\p{L}{0,8}?(?:表示|指出|說明|強調|認為|透露|指稱|宣布|指控|批評|質疑|呼籲))")]
    public static partial Regex Speaker();

    [GeneratedRegex($"^[^\uE000\uE003，,遭被獲有]{{0,30}}{Whom}")]
    public static partial Regex Object();

    [GeneratedRegex($"{Whom}{Rest}$")]
    public static partial Regex Subject();

    [GeneratedRegex($"(?:{Whom}{Rest}{Undergone}|(?:[裁諭][定准知令]|命|判處?|駁回|對|將){Whom}){Rest}$")]
    public static partial Regex Affected();

    [GeneratedRegex($"^{Opening}(?:(?:[因於在依由從自]{Rest})?{Undergone}{Rest}\uE004|(?:[因於依以經由]{Rest}|{Authority}?{Opening}{Acting})(?:{Paid}{Acting}\uE004|\uE004{NobodyNamed}))")]
    public static partial Regex Subjectless();

    [GeneratedRegex($@"^\s*{Authority}{Opening}{Acting}\uE004(?:公司|辦公室|帳戶|資產|財產)?$")]
    public static partial Regex Impersonal();
}
