using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.NewsModels.Corrections;

// A court detains one named suspect and grants cash bail to the remaining people.
internal static class SeparateBail
{
    private const string Number = "[0-9一二兩三四五六七八九十]+";
    private static readonly Regex Introduction = new("^(?:其中|除|僅|只有)(?:被告|嫌犯|犯嫌|共犯|主嫌)?$");
    private static readonly Regex Order = new(
        @"^(?:等\s*" + Number + @"\s*人)?(?:均|皆|全數)?" +
        @"(?:於[^，,之的家妻夫父母子女親友共犯與及或、]{0,2}(?:到案|歸案|緝獲|拘提|逮捕|落網|查獲|執行)時)?" +
        @"(?:已|業|即)?(?:經|遭|由|被)(?:(?:臺灣|台灣)?[^，,的之人家屬共犯\s]{0,3}(?:地方法院|地院)|法院|本院|法官)" +
        @"裁定(?:羈押|收押)(?:禁見|禁止接見)?(?:外)?$");
    private static readonly Regex Others = new("^(?:其餘|其他)(?:被告|嫌犯|犯嫌)?" + Number + "(?:人|名)(?:被告|嫌犯|犯嫌)?");
    private static readonly Regex Group = new(
        @"^(?:人|被告|嫌犯|犯嫌|[\p{IsCJKUnifiedIdeographs}-[之的及與為代由未否不]]{0,3}業者)?則?(?:均|皆|全數|分別|各)");
    private const string Amount = "[0-9一二兩三四五六七八九十百千萬億]+";
    private static readonly Regex Grant = new(
        @"^(?:則|均|皆|分別|各|全數|獲|以|經|由|諭知|命|法院|法官|裁定|准予|予以)*" +
        @"(?:新臺幣|新台幣)?(?:（下同）|\(下同\))?(?:" + Amount + "元?至)?" + Amount +
        @"元(?:不等)?(?:之?金額)?(?:交保|具保|保釋)[。．.!！；;]*$", RegexOptions.NonBacktracking);
    private static readonly Regex BailWord = new(EventTriggers.BailWords + "|保釋|請回|釋回|保證金");
    private static readonly Regex Change = new(CorrectionText.OtherCaseWords + "|改裁|改判|撤銷|撤回|抗告|重新裁定|原審|解除羈押|無保");
    private static readonly Regex Uncertain = new(EventCertainty.DoubtWords + "|後|改|撤|停|前|曾|尚|駁回|除外|重新|聲押|如|但|再次");

    internal static void Check(List<TaggedEntity> entities, List<EventQuestions.Question> asked,
        IReadOnlyList<IReadOnlyDictionary<string, float>> answers, List<EventAnswers.ListedEvents> listed, Func<string, string, bool> fits)
    {
        var suspects = asked.Zip(answers).Where(r => entities[r.First.Entity].Role == "PER-Suspect");
        foreach (var group in suspects.GroupBy(r => r.First.Entity))
            CheckPerson(entities[group.Key], entities, listed[group.Key], group, fits);
    }

    private static void CheckPerson(TaggedEntity owner, List<TaggedEntity> entities, EventAnswers.ListedEvents listed,
        IEnumerable<(EventQuestions.Question First, IReadOnlyDictionary<string, float> Second)> rows, Func<string, string, bool> fits)
    {
        if (!listed.Contains(NewsEventType.Bail) || !listed.Contains(NewsEventType.Detention)) return;
        var detention = rows.Where(r => !r.First.Whole && EventAnswers.Strong(r.Second.GetValueOrDefault("Detention")) &&
            !EventAnswers.Contrary(r.Second, "Detention")).Select(r => r.First).ToHashSet();
        ListedEventRules.CheckSupport(listed, (NewsEventType.Bail, NewsCertainty.Stated),
            rows.Select(r => (r.First, r.Second.GetValueOrDefault("Bail"))),
            q => detention.Contains(q) && Excludes(q.Sentence, q.Form, owner, entities) && fits(q.Form, q.Sentence));
    }

    private static bool Excludes(string sentence, string form, TaggedEntity owner, List<TaggedEntity> entities)
    {
        if (BailWord.Count(sentence) != 1 || Change.IsMatch(sentence)) return false;
        var parts = sentence.Split('，', ',');
        if (parts.Length < 2) return false;
        var detained = parts[^2].Trim();
        var rest = TextSpacing.RemoveWhiteSpace(parts[^1]);
        int at = detained.IndexOf(form, StringComparison.Ordinal);
        if (at < 0 || at != detained.LastIndexOf(form, StringComparison.Ordinal) ||
            !Introduction.IsMatch(detained[..at]) || !Order.IsMatch(detained[(at + form.Length)..])) return false;
        var rivals = entities.Where(e => !ReferenceEquals(e, owner)).SelectMany(e => e.Forms);
        if (rivals.Any(f => f.Contains(form, StringComparison.Ordinal) || detained.Contains(f, StringComparison.Ordinal)) ||
            owner.Forms.Append(owner.Name).Any(rest.Contains) || Uncertain.IsMatch(detained)) return false;

        var counted = Others.Match(rest);
        if (counted.Success) return Grant.IsMatch(rest[counted.Length..]);
        if (!detained.StartsWith(CorrectionText.ExceptMark) || !rest.StartsWith(CorrectionText.RemainderMark)) return false;
        var named = entities.Where(e => !ReferenceEquals(e, owner) && e.Forms.Any(rest.Contains)).ToList();
        return named is [{ Role: "PER-Suspect" } other] && other.Forms.Any(f => NamedRemainder(rest, f));
    }

    private static bool NamedRemainder(string rest, string form)
    {
        var prefix = CorrectionText.RemainderMark + form + CorrectionText.AndOthersMark;
        if (!rest.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var group = Group.Match(rest[prefix.Length..]);
        return group.Success && Grant.IsMatch(rest[(prefix.Length + group.Length)..]);
    }
}
