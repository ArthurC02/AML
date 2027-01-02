using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.PublicTextReading.Digest;

internal static partial class StateForms
{
    public const string ApprovalWords = "裁定|裁准|裁押|獲准|准予|批准|核准|諭令|諭知";
    public const string ExecutedStepWords = $"送押|{EventWords.DeliveredWords}(?!(?:執行)?(?:羈押|收押))";

    private const string One = "(?:\uE000\uE001*|\uE002+|\uE003+)(?:（\\d{1,3}歲?）)?";
    public const string Person = $"{One}(?:{OwnerForms.Joined}{One})*(?:等(?:[\\d兩二三四五六七八九十]*人)?)?(?:犯罪|\uE003)*";
    private const string CoName = $"(?<name>{OwnerForms.ByFamilyName}|{OwnerForms.NameLetter}{{2,3}}?)";

    public static string WithCoListed(string marked) => Roster().Replace(marked, roster =>
    {
        var read = roster.Value.ToCharArray();
        foreach (var name in roster.Groups["name"].Captures.Where(c => Surnames.IsCommonSurname(c.ValueSpan[0]))) read.AsSpan(name.Index - roster.Index, name.Length).Fill(OwnerForms.Unsettled);
        return new(read);
    });

    [GeneratedRegex($"(?:(?:(?<!\\p{{IsCJKUnifiedIdeographs}})|(?<=裁定|裁准|對|將|羈押|收押|逮捕))(?:{CoName}{OwnerForms.Joined})+)?{One}(?:{OwnerForms.Joined}(?:{One}|{CoName}(?={OwnerForms.Joined}|[\uE003，,均皆都等遭被獲經以]|羈押|收押|逮捕|批准|裁定|執行|決定|$)))*")]
    private static partial Regex Roster();

    private const string Level = "(?:地方|高等|人民|(?:中級|高級)人民)?";
    private const string CourtHouse = $"{Level}法院|地院|高院";
    private const string Court = $"{EventWords.PlaceWords}{{0,2}}(?:{CourtHouse}|{Level}檢察院|地檢署|公安局|公安機關|檢察機關)|法官|合議庭|檢察官|檢方|檢警|警方";
    private const string Bench = $"(?:{EventWords.PlaceWords}{{0,2}}(?:{CourtHouse})?(?:法官|合議庭)?(?<=[院官庭]))";
    public const string Authority = $"(?:{Court})";
    public const string When = @"(?>(?:[\d民國年月日時分昨今去晚（）()]|日前|前[天日年]|[上下]午|晚間|凌晨|上[週周月])+|" + EventWords.SameDayWords + ")";
    public const string Adverbial = $"(?:{When}|依法|依職權|以涉嫌[^，,遭被獲經疑傳否]{{1,20}}罪[名嫌]?|當[庭場]|隨即|隨後|旋即|立即|業已|已經?|並且?|且|而|但|再|另|也|亦|均|[一二三]審|(?:訊問?|開庭|複訊|審理|更裁)後|後(?![天日])|\\s)";
    public const string Adverb = $"(?>{Adverbial}*)";
    private const string Because = "(?:(?:因|涉嫌?|犯)[^，,遭被獲經疑傳否]{1,20}|[^，,遭被獲經疑傳否]{1,4}期間)";
    private const string By = $"(?:[遭被獲經]{Authority}?{Adverb})";
    private const string Whom = $"(?:[對將]{Person}{Adverb}(?:作出)?)";
    private const string Front = $"^{Adverb}(?:{Authority}{Adverb}{Whom}?|{Person}{Adverb}(?:{Because}?{By})?|{By})?";
    private const string Ruled = $"(?:{ApprovalWords})";
    private const string Ordered = $"(?:{Authority}?{Adverb}(?:[明後][天日])?(?:[對將]?{Person})?{Adverb}(?:執行|延長)?)";
    private const string NoContact = "並?(?:禁見|禁止接見(?:通信)?)";
    public const string Rest = $@"(?:{Person}|決定|{NoContact}|[\d一二三四五六七八九十兩]+個?月|確定|在案|{When}|\s)*$";
    private const string Allowed = $"(?:裁准|准予|批准|核准){Authority}?\uE004(?:{Person})?(?:{NoContact})?[之的]?聲請\\s*$";
    private const string Obtained = $"(?:獲准|(?:獲得?|經)(?:{Authority})?(?:裁准|裁定|批准|核准|准予))";

    [GeneratedRegex($"{Front}(?:{Ruled}{Ordered}\uE004{Rest}|(?<!(?:警方|檢警|公安機關)[^，,]*)(?:決定\uE004{Rest}|(?<=作出)\uE004決定$)|{Allowed}|(?:聲請)?\uE004(?:{Person}|{NoContact}|[之的]|聲請)*{Adverb}{Obtained}\\s*$)")]
    public static partial Regex Granted();

    [GeneratedRegex($"{Obtained}\\s*$")]
    public static partial Regex EndsInGrant();

    [GeneratedRegex($"{Front}(?:(?:{Ruled})(?:後(?![天日])|並){Adverb})?(?:執行|{EventWords.DeliveredWords})\uE004{Rest}")]
    public static partial Regex Executed();

    [GeneratedRegex($"^(?!.*另){Adverb}[遭被]?{Bench}{Adverb}(?:裁定)?駁回(?:(?:檢方|檢察官|地檢署)?(?:所提)?[之的]?聲請)?\\s*$")]
    public static partial Regex RefusesTheRequest();

    [GeneratedRegex($"^{Adverb}(?:[經獲]?{Bench})?{Adverb}(?:裁准|准許|准予|批准|核准|獲准)[之的]?(?:聲請)?\\s*$")]
    public static partial Regex GrantsTheRequest();

    [GeneratedRegex($"^(?:{Bench})?{Adverb}$")]
    public static partial Regex OpensTheAnswer();

    [GeneratedRegex("^(?:但|惟|不過|然而)?[^，,]{0,10}(?:否認|澄清)(?:$|此[事說]|(?:有|已|並未|沒有)?(?:執行|逮捕|羈押|送押|裁定))")]
    public static partial Regex Denied();

    [GeneratedRegex("^如(?![今何此期願數實同常果下])")]
    public static partial Regex Condition();

    [GeneratedRegex($"{Front}\uE004{Rest}")]
    public static partial Regex Plain();

    [GeneratedRegex("[並且]|後(?![天日])")]
    public static partial Regex NextStep();

    [GeneratedRegex("將(?:依法|立即|隨即|再|[明翌隔][日天]|(?:[於對由]|在(?!場))[^，,遭被獲經]{0,10})?$|(?:準備|等候|等待|(?<![模虛])擬|預定|打算)[^，,遭被獲經]{0,10}$|待(?:法院|法官|檢方|檢察官|警方)?(?:(?:裁定|裁准|核准|批准)後)?$")]
    public static partial Regex Planned();

    [GeneratedRegex("(?:不|未|免|撤回)$")]
    public static partial Regex NotAsked();
}
