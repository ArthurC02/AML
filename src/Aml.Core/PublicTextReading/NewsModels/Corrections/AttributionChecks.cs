using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventAnswers;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.TaggedEntity;
using static Aml.Core.PublicTextReading.NewsModels.Corrections.CorrectionText;

namespace Aml.Core.PublicTextReading.NewsModels.Corrections;

internal static class AttributionChecks
{
    private static readonly Regex SeparateInquiry = new("另案(?:" + EventTriggers.InquiryWords + ")");

    // A custody ruling can recount the lower court's sentence or the
    // current prison term without describing a separate prosecution.
    private static readonly Regex CustodyHistory = new(
        @"^被告(?:於|因|就)本(?:案|件)[^，,]{0,24}羈押[^，,]{0,24}原審法院[^，,]{0,12}釋放.*(?:原判決|原審判決|一審判決|第一審判決)",
        RegexOptions.NonBacktracking);
    private static readonly Regex ReleaseMotion = new(
        @"^[^，,]{0,4}被告[^，,]{0,12}聲請(?:具保)?停止羈押[，,]本(?:案|件)(?:業經|已經|經)本院判處(?:有期徒刑|無期徒刑|拘役)");
    // Prospective imprisonment can be part of a flight-risk assessment.
    private static readonly Regex FutureTerm = new("(?<=將[^，,曾已前舊]{0,2})入監(?=執行[^，,]*[，,][^，,]*(?:逃匿|逃亡|逃避|規避)[^，,]*(?:之虞|可能|風險))");
    private static readonly Regex SeparateRecord = new(
        "罪|犯|另|他件|他人|其他|它案|前案|前件|前次|上次|他案|別案|舊案|上案|該案|新案|各案|兩案|數案|案號|字第|案外|案底|無關|" +
        "前科|前嫌|前刑|前因|前經|曾|過往|歷次|歷來|多次|素行|紀錄|記錄|先前|過去|以往|之前|早年|原有|既往|去年|前年|上年|年前|" +
        "執行完|執畢|刑滿|假釋|獄|出監|入監|服刑|執行中|判刑|被判|判決確定|確定判決|行刑|已受|緩刑|起訴|公訴|同案被告|證人|被害人|" +
        "判處(?:有期徒刑|無期徒刑|拘役).*判處(?:有期徒刑|無期徒刑|拘役)");

    private static bool CurrentCustodyOnly(string sentence, List<TaggedEntity> entities) =>
        sentence.Length <= MaxQuote && (CustodyHistory.IsMatch(sentence) || ReleaseMotion.IsMatch(sentence)) &&
        !SeparateRecord.IsMatch(FutureTerm.Replace(sentence, " ")) && !NamesPerson(sentence, entities);

    private static bool NamesPerson(string text, List<TaggedEntity> entities) =>
        entities.Any(e => !IsOrganisation(e.Role) && e.Forms.Any(text.Contains));

    // A judgment may list the suspected offences without reporting that charges were filed.
    private static readonly Regex SuspectedOffence = new("被告.*第[0-9０-９零一二三四五六七八九十百千之]+條.*罪嫌", RegexOptions.NonBacktracking);
    private static readonly Regex Prosecution = new("[訴檢控]|提告|聲請|簡易判決|求刑|移送");

    // Runs after every model question, so it spends no classification.
    internal static void CheckAttribution(List<TaggedEntity> entities, List<Question> asked,
        IReadOnlyList<IReadOnlyDictionary<string, float>> answers, List<ListedEvents> listed,
        Func<string, string, bool> fits, bool judgment)
    {
        var suspects = asked.Zip(answers).Where(row => entities[row.First.Entity].Role == "PER-Suspect");
        foreach (var rows in suspects.GroupBy(row => row.First.Entity))
            CheckPerson(new Attribution(listed[rows.Key], [.. rows], fits), entities, judgment);
    }

    private static void CheckPerson(Attribution person, List<TaggedEntity> entities, bool judgment)
    {
        person.Check(NewsEventType.PriorRecord, "prior", q => judgment && CurrentCustodyOnly(q.Sentence, entities));
        person.Check(NewsEventType.Indictment, "Indictment", q => judgment && !q.Whole &&
            !q.Sentence.Contains(q.Form, StringComparison.Ordinal) && SuspectedOffence.IsMatch(q.Sentence) && !Prosecution.IsMatch(q.Sentence));
        person.Check(NewsEventType.Investigation, "Investigation", q => q.Whole && SeparateOnly(q.Sentence, entities));
    }

    private sealed class Attribution(ListedEvents events, List<(Question First, IReadOnlyDictionary<string, float> Second)> rows,
        Func<string, string, bool> fits)
    {
        public void Check(NewsEventType type, string label, Func<Question, bool> excluded) =>
            ListedEventRules.CheckSupport(events, (type, NewsCertainty.Stated), rows.Select(r => (r.First, r.Second.GetValueOrDefault(label))),
                q => excluded(q) && fits(q.Form, q.Sentence));
    }

    private static readonly Regex WholeGroup = new("全案|全體|全數|全部|所有|其餘|均|皆|一併|同案|其等|渠等");

    private static bool SeparateOnly(string sentence, List<TaggedEntity> entities)
    {
        if (SeparateInquiry.Count(sentence) != 1 || EventTriggers.InvestigationPattern().IsMatch(SeparateInquiry.Replace(sentence, " "))) return false;
        var parts = Clauses(sentence).Select(m => m.Value).ToList();
        int at = parts.FindIndex(s => SeparateInquiry.IsMatch(s));
        if (at < 0 || Regex.IsMatch(parts[at], CorrectionText.SameCaseWords)) return false;
        var subject = at == 0 ? parts[at] : parts[at - 1] + "，" + parts[at];
        if (WholeGroup.IsMatch(subject) || NamesGroup(subject)) return false;
        return entities.Any(e => e.Role == "PER-Suspect" && e.Forms.Any(f => subject.Contains(f, StringComparison.Ordinal)) &&
            !SentenceText.OnlyAsRelation(subject, e.Forms));
    }
}
