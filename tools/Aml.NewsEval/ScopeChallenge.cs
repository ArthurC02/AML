using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel.TextCleaning;

// Post-read sensitivity check on the text-only gate. The first batch is the original
// sentence pass. Neither the paired controls nor their edited inputs count as support.
internal sealed class ScopeChallenge(INewsModel source) : INewsModel
{
    private static readonly Regex Separate = new("另案|另一起|另一案|另宗|前案|另件|另有一案");
    private static readonly Regex Inquiry = new("偵辦|調查|偵查|立案|偵結");
    private static readonly Regex Item = new("手機|電腦|毒品|筆記|門號|藥物|器具|印章|證物|硬碟");
    private static readonly Regex Seizure = new("扣押|查扣|扣得|扣案|沒收");
    private static readonly Regex Asset = new("現金|款項|金額|財產|資產|所得|帳戶|帳號|存款|餘額|現鈔|不動產|土地|房屋|股權|虛擬貨幣|車輛|汽車|[萬億千百0-9０-９]元");
    internal sealed record Support(string Form, string Sentence, string Label, float Score);
    private List<Support>? first;

    public string Version => source.Version;
    public Func<string, string, bool>? EventInputFits => source.EventInputFits;
    public IReadOnlyList<TaggedSpan> Tag(string text) => source.Tag(text);

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        var answers = source.Events(text, pairs);
        first ??= [.. from row in pairs.Zip(answers)
                      from score in row.Second
                      where score.Value >= EventAnswers.EventThreshold
                      select new Support(row.First.Mention, row.First.Sentence, score.Key, score.Value)];
        return answers;
    }

    internal NewsModelReadout Apply(NewsModelReadout reading, string text, NewsGate.Mode mode)
    {
        if (first is null || EventInputFits is not { } fits) return reading;
        if (mode != NewsGate.Mode.Roster)
            reading = reading with { Entities = reading.Entities.Select(e => Filter(e, first, fits)).ToList() };
        return mode == NewsGate.Mode.Challenge ? reading : RosterProbe.Apply(reading, text, first, fits);
    }

    private static NewsModelEntity Filter(NewsModelEntity entity, List<Support> rows, Func<string, string, bool> fits)
    {
        if (entity.Organisation || entity.Party != NewsParty.Suspect) return entity;
        var forms = entity.OtherForms.Append(entity.Name).ToHashSet();
        bool Keep(NewsModelEvent step)
        {
            var label = NewsGate.EventLabel(step);
            if (label is not ("Investigation" or "AssetRestraint")) return true;
            var strong = rows.Where(r => r.Label == label && forms.Contains(r.Form)).ToList();
            if (!strong.Any(r => TextCharacters.Head(r.Sentence, EventQuestions.MaxQuote) == step.Quote)) return true;
            bool Concern(string text) => label == "Investigation"
                ? Regex.Split(text, "[，。；：,;]").Any(c => Separate.IsMatch(c) && Inquiry.IsMatch(c))
                : Item.IsMatch(text) && Seizure.IsMatch(text) && !Asset.IsMatch(text);
            return !Concern(step.Quote) || strong.Any(r => !fits(r.Form, r.Sentence) || !Concern(r.Sentence) ||
                label == "Investigation" && forms.Any(f => r.Sentence.Contains(f, StringComparison.Ordinal)));
        }
        return entity with { Events = entity.Events.Where(Keep).ToList() };
    }

    private sealed class Example : INewsModel
    {
        public string Version => "fixture";
        public Func<string, string, bool>? EventInputFits => (_, _) => true;
        public IReadOnlyList<TaggedSpan> Tag(string text) => [];
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
            => pairs.Select(p => (IReadOnlyDictionary<string, float>)new Dictionary<string, float>
            {
                ["Investigation"] = p.Mention == "甲某" ? 0.4f : 0.39f
            }).ToList();
    }

    internal static void SelfTest()
    {
        const string other = "另案偵辦。", taken = "查扣手機。";
        static bool Kept(string sentence, NewsEventType type, bool fits = true, string? more = null, string? quote = null)
        {
            var step = new NewsModelEvent(type, NewsCertainty.Stated, 0.9, quote ?? TextCharacters.Head(sentence, EventQuestions.MaxQuote));
            var suspect = new NewsModelEntity("甲某", ["甲姓男子"], false, NewsParty.Suspect, true, 1, [step], []);
            List<Support> rows = [new("甲某", sentence, type.ToString(), 0.9f)];
            if (more is not null) rows.Add(new("甲姓男子", more, type.ToString(), 0.9f));
            return Filter(suspect, rows, (_, _) => fits).Events.Count == 1;
        }
        const NewsEventType inquiry = NewsEventType.Investigation, seizure = NewsEventType.AssetRestraint;
        if (Kept(other + new string('字', 210), inquiry) || !Kept("甲姓男子" + other, inquiry) ||
            !Kept(other, inquiry, false) || !Kept(other, inquiry, more: "本案偵辦。") ||
            !Kept(other, inquiry, quote: "另一案偵查。") || !Kept(new string('字', 210) + other, inquiry) ||
            Kept(taken, seizure) || !Kept("查扣手機及現金。", seizure) || !Kept(taken, seizure, more: "凍結帳戶。"))
            throw new InvalidDataException();

        var observer = new ScopeChallenge(new Example());
        var step = new NewsModelEvent(inquiry, NewsCertainty.Stated, 0.4, other);
        var owner = new NewsModelEntity("甲某", [], false, NewsParty.Suspect, true, 1, [step], []);
        var sample = new NewsModelReadout("fixture", [owner, owner with { Name = "乙某" },
            owner with { Party = NewsParty.Victim }, owner with { Organisation = true }]);
        observer.Events(other, [("甲某", other), ("乙某", other)]);
        observer.Events(other, [("甲某", "本案偵辦。")]);
        if (!observer.Apply(sample, other, NewsGate.Mode.Challenge).Entities.Select(e => e.Events.Count).SequenceEqual([0, 1, 1, 1]))
            throw new InvalidDataException();
    }
}
