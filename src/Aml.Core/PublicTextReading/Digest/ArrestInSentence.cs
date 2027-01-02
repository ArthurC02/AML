using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.PublicTextReading.Digest;

internal static partial class ArrestInSentence
{
    private const string Officers = $"(?:{StateForms.Authority}|員警|民警|警察)";
    private const string OfStation = "[\uE000-\uE003\\p{IsCJKUnifiedIdeographs}-[令命示請求准遭被]]";
    private const string Station = $"(?:{EventWords.PlaceWords}{{0,2}}公安局(?:{OfStation}{{1,4}}分局)?|{OfStation}{{2,8}}分局)";
    private const string DoneBy = $"(?>(?:(?![遭被]){Officers}|{StateForms.Adverbial}|[男女]子|[當同翌隔次]年|{StateForms.Person}|循線|持拘票|攻堅)*)";
    private const string TakenOn = $"(?:(?:[將把]{StateForms.Person}|[遭被]){DoneBy})";
    private const string OnTheSpot = $"(?<=當場(?:[將把]{StateForms.Person}|[遭被])?)";
    private const string Seized = "(?>(?:[^是屬為係]{0,8}?(?:現金|毒品|手機|電腦|贓款|贓物|贓證物|證物|槍枝|子彈|帳冊|存摺|提款卡|金融卡))+)";
    private const string Referred = "(?>(?:[^是屬為係]{0,6}?(?:地檢署|檢察署|檢察院|法院|檢方|法辦|偵辦|歸案))*)";
    private const string Suspect = $"(?:[潛外在]?逃\\d{{1,2}}年[的後]?)?(?:{StateForms.Adverbial}|涉案|男子|女子|犯嫌|(?:犯罪)?嫌疑人|被告人?)*\uE000?";
    private const string Suspected = "(?:因?涉嫌[^是屬為係遭被]{1,15})";

    public static bool MayBeDone(NewsClause clause) =>
        SourcePlace.Only(clause.Sentence.Quote, clause.Sentence.News.Text.Written) is not null
        && !clause.Sentence.Clauses.Exists(c => c.Start < clause.Start ? NotToldAsDone().IsMatch(c.Read) : c.Start > clause.Start && !(Follows().IsMatch(c.Read) || TellsStep(c)));

    public static bool IsDone(Telling told, string marked, string form)
    {
        var before = told.Clause.Sentence.Clauses.FindAll(c => c.Start < told.Clause.Start);
        if (!CarriedOut().IsMatch(form)) return false;
        return before.Count == 0 || (Arrested(told, marked) is { } name && before.TrueForAll(c => LeadsToArrest(c, name)));
    }

    private static string? Arrested(Telling told, string marked)
    {
        if (IsPassive().Match(marked) is { Success: true } passive) return told.Clause.Read[passive.Index..(passive.Index + passive.Length - 1)];
        return NamesNobody().IsMatch(marked) && told.Owners is [var one] ? told.Clause.Sentence.News.Blanked.Substring(one.At, one.Length) : null;
    }

    private static bool LeadsToArrest(NewsClause clause, string name)
    {
        string Marked(string read) => read.Replace(name, OwnerForms.Named.ToString(), StringComparison.Ordinal);
        return LeadsTo().IsMatch(Marked(clause.Read)) || (TellsStep(clause) && IsTaken().IsMatch(Marked(clause.Read[..clause.Triggers[^1].At])));
    }

    private static bool TellsStep(NewsClause clause) =>
        clause.Triggers is [.., var last] && clause.Certainty(last) == NewsCertainty.Stated
        && EndsClause().IsMatch(clause.Read[last.End..]) && !SpeaksOfReport().IsMatch(clause.Read);

    [GeneratedRegex($"^(?![將把])(?:{DoneBy}{TakenOn}?{OnTheSpot}\uE004(?:{StateForms.Person})?{StateForms.Rest}|{DoneBy}{TakenOn}\uE004到案{StateForms.Rest}|{Officers}{DoneBy}\uE004{StateForms.Person}到案{StateForms.Rest}|{DoneBy}[遭被](?:{Officers}|{Station})?{StateForms.Adverb}執行\uE004{StateForms.Rest})")]
    private static partial Regex CarriedOut();

    [GeneratedRegex("[令命示求囑]\\W*$|[劇腳]本|演[練習]|模擬|虛構|計[畫劃]|打算|準備|否認|駁斥|闢謠|澄清|[謠誤]傳|傳聞|假(?:消息|新聞)|不實")]
    private static partial Regex NotToldAsDone();

    [GeneratedRegex("\uE000\uE001*[遭被]")]
    private static partial Regex IsPassive();

    [GeneratedRegex("^[^\uE000-\uE003]*[遭被][^\uE000-\uE003]*$")]
    private static partial Regex NamesNobody();

    [GeneratedRegex($"^(?:{Officers}|{StateForms.Adverbial}|現場|同時|全案)*(?:(?:查扣|扣得|查獲|起獲|起出|搜出|扣押){Seized}|(?:[依以][^是屬為係]{{2,15}})?(?:移送|函送|解送|送辦){Referred}|[^是屬為係未沒無不否非]{{0,4}}坦承犯行|[現仍]?羈押[於于在][^是屬為係]{{0,10}}看守所|(?:一直)?未?被?收監|[本該全]?案件?[正仍]?在?(?:進一步)?(?:偵辦|偵查|審理|調查)中)\\W?$")]
    private static partial Regex Follows();

    [GeneratedRegex($"^(?:{StateForms.When}|{Suspect}{Suspected}(?<=罪)|{Suspect}(?:在[^是屬為係]{{2,8}}|主動)?到{Station}投案(?:自首)?|{StateForms.Adverb}[經被]?{EventWords.ProsecutorsApprove}(?:逮捕)?)\\W?$")]
    private static partial Regex LeadsTo();

    [GeneratedRegex($"^{Suspect}{Suspected}?(?:{StateForms.Adverb}[於于在]?{StateForms.When})?[遭被](?:{Officers}|{Station})?{StateForms.Adverb}(?:立案|批准|核准)?$")]
    private static partial Regex IsTaken();

    [GeneratedRegex("^(?:候傳|後|[\\d一二三四五六七八九十兩]+[年月個]+)*\\W?$")]
    private static partial Regex EndsClause();

    [GeneratedRegex("[是屬為係虛誤謊謠聞息否駁闢澄]|假(?!釋)|(?<!候)傳")]
    private static partial Regex SpeaksOfReport();
}
