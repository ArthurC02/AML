using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Infra.PublicTextReading.Onnx;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;

internal sealed partial class ContextProbe(INewsModel reader, INewsModel head, BertWordPiece tokenizer) : INewsModel
{
    private readonly List<Support> supports = [];
    private readonly List<(string Form, string Sentence)> explicitPairs = [];
    private int remaining = 1200;
    private int repeats;
    public int Cued { get; private set; }
    public int Exhausted { get; private set; }
    public int Tested { get; private set; }
    public int Positive { get; private set; }
    public int Added { get; private set; }
    private static readonly Regex Collective = new("(?<![平同相對])等共?[0-9０-９一二兩三四五六七八九十百餘多數]*(?:人|名|位|嫌|被告)|均遭|均被|共同|一併|兩人|二人|全數");
    private readonly record struct Support(string Form, string Sentence, NewsEventType Type, float Score);
    public string Version => reader.Version;
    public IReadOnlyList<TaggedSpan> Tag(string text) => reader.Tag(text);

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        remaining -= pairs.Count;
        repeats += pairs.Count - pairs.Distinct().Count();
        var answers = reader.Events(text, pairs);
        foreach (var ((form, sentence), labels) in pairs.Zip(answers))
        {
            if (sentence.Contains(form, StringComparison.Ordinal))
            {
                explicitPairs.Add((form, sentence));
                continue;
            }
            if (sentence.Length > EventQuestions.MaxQuote) continue;
            foreach (var (label, score) in labels)
                if (score >= EventAnswers.EventThreshold && label is
                    "Investigation" or "Referral" or "Indictment" or "Questioning" or "Arrest" or "Detention" or "Bail")
                    supports.Add(new(form, sentence, Enum.Parse<NewsEventType>(label), score));
        }
        return answers;
    }

    private static IEnumerable<string> Forms(NewsModelEntity e) => e.OtherForms.Append(e.Name).Distinct();
    private static bool Suspect(NewsModelEntity e) => !e.Organisation && e.Party == NewsParty.Suspect;

    private static bool InScope(string action, IEnumerable<string> others) =>
        !others.Any(s => action.Contains(s, StringComparison.Ordinal)) || Collective.IsMatch(action);

    private static readonly Dictionary<NewsEventType, Regex> Cues = new()
    {
        [NewsEventType.Arrest] = new("逮捕|拘提|拘捕|緝獲|緝捕|落網"),
        [NewsEventType.Bail] = new("交保|具保|保釋|責付|限制住居|限制出境"),
        [NewsEventType.Detention] = new("羈押|收押|聲押|延押"),
        [NewsEventType.Indictment] = new("提起公訴|聲請簡易判決處刑|(?<!不)起訴(?!書)"),
        [NewsEventType.Investigation] = new("偵辦|偵查(?![隊佐庭員])|調查(?![局處站官員])|立案"),
        [NewsEventType.Questioning] = new("約談|傳喚|訊問|複訊|到案說明|通知到案"),
        [NewsEventType.Referral] = new("移送|函送|送辦"),
        [NewsEventType.Search] = new("搜索|搜查"),
        [NewsEventType.WantedNotice] = new("通緝"),
        [NewsEventType.AssetRestraint] = new("扣押|查扣|凍結|查封|禁止處分|警示帳戶|圈存")
    };
    private static readonly Regex Clause = new(@"[^，,；;。！？!?\r\n]+");

    private static IEnumerable<(NewsEventType Type, string Removed)> Controls(string clause, string form)
    {
        var position = clause.IndexOf(form, StringComparison.Ordinal);
        if (position < 0 || position != clause.LastIndexOf(form, StringComparison.Ordinal)) yield break;
        foreach (var (type, pattern) in Cues)
        {
            if (pattern.Matches(clause) is not [var word]) continue;
            if (word.Index < position + form.Length && word.Index + word.Length > position) continue;
            var removed = clause.Remove(word.Index, word.Length);
            int expected = word.Index > position ? position : position - word.Length;
            if (removed.IndexOf(form, StringComparison.Ordinal) == expected &&
                removed.LastIndexOf(form, StringComparison.Ordinal) == expected)
                yield return (type, removed);
        }
    }

    private List<NewsModelEvent> Local(string text, HashSet<string> forms, List<string> rivals,
        List<NewsModelEvent> events)
    {
        var probe = new LocalProbe(this, head, text, rivals, events.Select(e => e.Type).ToHashSet());
        foreach (var (form, sentence) in explicitPairs.Distinct().Where(p => forms.Contains(p.Form)))
            probe.ProbeSentence(form, sentence);
        return probe.Finish();
    }

    private bool Fits(string form, string sentence)
    {
        if (sentence.Length > 460 || EventQuery.Input(tokenizer, form, sentence).Ids.Length >= 512) return false;
        var folded = TextFolding.NfkcKeepingLength(sentence);
        var name = TextFolding.NfkcKeepingLength(form);
        return name.Length > 0 && folded.Split(name, StringSplitOptions.None).Select(s => s.Length)
            .SequenceEqual(sentence.Split(form, StringSplitOptions.None).Select(s => s.Length));
    }

    private bool Confirm(string text, Support step, string named)
    {
        string[] windows = [named, named + "\n" + step.Sentence, step.Sentence + "\n" + named];
        if (remaining < windows.Length || !windows.All(w => Fits(step.Form, w))) return false;
        remaining -= windows.Length;
        var answers = head.Events(text, windows.Select(w => (step.Form, w)).ToList());
        var key = step.Type.ToString();
        return Controlled(answers[0][key], answers[1][key], answers[2][key]);
    }

    private static bool Controlled(float name, float forward, float reverse) =>
        name < EventAnswers.EventThreshold && forward >= EventAnswers.EventThreshold && reverse >= EventAnswers.EventThreshold;

    private static string? Nearest(List<string> sentences, string form, string action)
    {
        int index = sentences.IndexOf(action);
        if (index < 0 || index != sentences.LastIndexOf(action)) return null;
        for (int d = 1; d < sentences.Count; d++)
        {
            if (index >= d && sentences[index - d].Contains(form, StringComparison.Ordinal)) return sentences[index - d];
            if (index + d < sentences.Count && sentences[index + d].Contains(form, StringComparison.Ordinal)) return sentences[index + d];
        }
        return null;
    }

    private static (HashSet<string> Forms, List<string> Rivals) Owners(IReadOnlyList<NewsModelEntity> entities, NewsModelEntity person)
    {
        var others = entities.Where(e => !ReferenceEquals(e, person)).ToList();
        var rivals = others.Where(Suspect).SelectMany(Forms).ToList();
        var forms = Forms(person).Where(f => f.Length > 1 && !others.SelectMany(Forms)
            .Any(o => o.Contains(f, StringComparison.Ordinal))).ToHashSet();
        return (forms, rivals);
    }

    internal NewsModelReadout Apply(string text, NewsModelReadout result, bool scoped, bool local, bool reuse)
    {
        var sentences = EventQuestions.Sentences(text);
        var entities = result.Entities;
        var augmented = entities.Select(p => AugmentScoped(text, sentences, entities, p, scoped)).ToList();
        if (reuse) remaining += repeats;
        if (local)
            for (int i = 0; i < entities.Count; i++)
                augmented[i] = AugmentLocal(text, entities, entities[i], augmented[i]);
        return result with { Entities = augmented };
    }

    private NewsModelEntity AugmentScoped(string text, List<string> sentences, IReadOnlyList<NewsModelEntity> entities,
        NewsModelEntity person, bool scoped)
    {
        if (!Suspect(person)) return person;
        var (forms, rivals) = Owners(entities, person);
        var events = person.Events.ToList();
        var choices = supports.Where(q => forms.Contains(q.Form) &&
            !Forms(person).Any(f => q.Sentence.Contains(f, StringComparison.Ordinal)));
        foreach (var step in choices.OrderByDescending(s => s.Score))
        {
            if (events.Exists(e => e.Type == step.Type) || scoped && !InScope(step.Sentence, rivals)) continue;
            var named = Nearest(sentences, step.Form, step.Sentence);
            if (named is null || !Confirm(text, step, named)) continue;
            events.Add(new(step.Type, NewsCertainty.Stated, Math.Round((double)step.Score, 2), step.Sentence));
        }
        return events.Count > person.Events.Count
            ? person with { Events = events.OrderByDescending(e => e.Probability).ThenBy(e => e.Type).ToList() }
            : person;
    }

    private NewsModelEntity AugmentLocal(string text, IReadOnlyList<NewsModelEntity> entities,
        NewsModelEntity person, NewsModelEntity current)
    {
        if (!Suspect(person)) return current;
        var (forms, rivals) = Owners(entities, person);
        var events = current.Events.ToList();
        events.AddRange(Local(text, forms, rivals, events));
        return events.Count > current.Events.Count
            ? current with { Events = events.OrderByDescending(e => e.Probability).ThenBy(e => e.Type).ToList() }
            : current;
    }
}
