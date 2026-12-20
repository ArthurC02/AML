using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.TextCleaning;
using Support = ScopeChallenge.Support;

// Test whether an earlier list and a distinct shared step can support a later group reference.
// A peer can corroborate the link but cannot supply the person's score.
internal static class RosterProbe
{
    private static readonly Regex Group = new("(?<![平同相對])等共?[0-9０-９一二兩三四五六七八九十百餘多數]*(?:人|名|位|嫌|被告)|均遭|均被|共同|一併|兩人|二人|全數|分別");
    private static readonly Regex Boundary = new("另案|另一起|另一案|另宗|前案|另件|另有一案|先前|曾經|曾因|前因|曾遭|之前|前曾|早在|當時");
    private static readonly Dictionary<string, Regex> Terms = new()
    {
        ["Investigation"] = new("偵辦|偵查(?![隊佐庭員])|調查(?![局處站官員])|立案|偵結|查辦"),
        ["Referral"] = new("移送|函送|送辦|送請"),
        ["Indictment"] = new("提起公訴|聲請簡易判決處刑|(?<!不)起訴(?!書)"),
        ["Questioning"] = new("約談|傳喚|訊問|複訊|到案說明|通知到案|偵訊|訊後|詢問|應訊|傳訊"),
        ["Arrest"] = new("逮捕|拘提|拘捕|緝獲|緝捕|落網|逮獲|抓獲|查獲|逮回|拘獲|到案"),
        ["Detention"] = new("羈押|收押|聲押|延押|在押|押禁|禁見|裁押"),
        ["Bail"] = new("交保|具保|保釋|責付|限制住居|限制出境|無保請回|釋回|保證金")
    };

    private static IEnumerable<string> Forms(NewsModelEntity e) => e.OtherForms.Append(e.Name).Distinct();
    private static bool Names(string sentence, string[] forms) =>
        forms.Any(f => sentence.Contains(f, StringComparison.Ordinal)) && !SentenceText.OnlyAsRelation(sentence, forms);

    internal static NewsModelReadout Apply(NewsModelReadout reading, string text, List<Support> rows, Func<string, string, bool> fits)
    {
        var lines = EventQuestions.Sentences(text);
        if (EventQuestions.IsRelease(lines)) return reading;
        var suspects = reading.Entities.Where(e => !e.Organisation && e.Party == NewsParty.Suspect).ToList();
        var forms = reading.Entities.SelectMany(Forms).ToList();
        var unique = forms.Where(f => f.Length > 1 && forms.Count(other => other.Contains(f, StringComparison.Ordinal)) == 1).ToHashSet();
        var people = suspects.Select(e => (Entity: e, Names: Forms(e).Where(unique.Contains).ToArray())).ToList();

        IEnumerable<NewsModelEvent> Propose(NewsModelEntity owner)
        {
            if (!suspects.Contains(owner) || owner.Events.Count == 0) yield break;
            var mine = rows.Where(r => unique.Contains(r.Form) && Forms(owner).Contains(r.Form)).ToList();
            foreach (var set in mine.Where(r => Terms.ContainsKey(r.Label)).GroupBy(r => r.Label))
            {
                var top = set.MaxBy(r => r.Score)!;
                var type = Enum.Parse<NewsEventType>(top.Label);
                if (owner.Events.Any(e => e.Type == type) || !fits(top.Form, top.Sentence) ||
                    Forms(owner).Any(f => top.Sentence.Contains(f, StringComparison.Ordinal)) ||
                    mine.Any(r => r.Sentence == top.Sentence && r.Label.StartsWith(top.Label + "-", StringComparison.Ordinal))) continue;
                var index = lines.IndexOf(top.Sentence);
                if (index <= 0 || index != lines.LastIndexOf(top.Sentence) || Boundary.IsMatch(top.Sentence)) continue;
                var quote = TextCharacters.Head(top.Sentence, EventQuestions.MaxQuote);
                if (lines.Count(s => TextCharacters.Head(s, EventQuestions.MaxQuote) == quote) != 1) continue;
                var earlier = lines.Take(index).Reverse().TakeWhile(s => !Boundary.IsMatch(s)).ToList();
                var clauses = Regex.Matches(top.Sentence, @"[^，,；;。！？!?\r\n]+")
                    .Where(c => c.Index + c.Length <= quote.Length && Group.IsMatch(c.Value) && Terms[top.Label].IsMatch(c.Value))
                    .Select(c => c.Value).ToList();
                if (clauses.Count == 0) continue;
                bool Linked(NewsModelEntity peer, string[] names) =>
                    !ReferenceEquals(owner, peer) && clauses.Any(c => Names(c, names)) &&
                    peer.Events.Any(e => NewsGate.EventLabel(e) == top.Label && e.Quote == quote) &&
                    earlier.Any(s => Names(s, [top.Form]) && Names(s, names)) &&
                    SharedStep(owner, peer, earlier, lines);
                if (people.Any(p => Linked(p.Entity, p.Names)))
                    yield return new NewsModelEvent(type, NewsCertainty.Stated, Math.Round(top.Score, 2), quote);
            }
        }
        // Always link against the unmodified reading.
        return reading with { Entities = reading.Entities.Select(e => e with { Events = [.. e.Events, .. Propose(e)] }).ToList() };
    }

    private static bool SharedStep(NewsModelEntity owner, NewsModelEntity peer, List<string> earlier, List<string> lines) =>
        owner.Events.Any(a => a.Type != NewsEventType.PriorRecord && a.Certainty == NewsCertainty.Stated &&
            peer.Events.Any(b => a.Type == b.Type && a.Certainty == b.Certainty && a.Quote == b.Quote) &&
            earlier.Any(s => TextCharacters.Head(s, EventQuestions.MaxQuote) == a.Quote) &&
            lines.Count(s => TextCharacters.Head(s, EventQuestions.MaxQuote) == a.Quote) == 1);

    internal static void SelfTest()
    {
        const string start = "甲某與乙某接受調查。", action = "乙某等人均遭約談。";
        static NewsModelEntity Person(string name, params NewsModelEvent[] events) =>
            new(name, [], false, NewsParty.Suspect, false, 1, events, []);
        static NewsModelEvent[] Trial(string text, bool fits = true, bool shared = true, bool ambiguous = false,
            bool conflict = false, string act = action, string earlier = start, bool peerOnly = false)
        {
            var anchor = new NewsModelEvent(NewsEventType.Investigation, NewsCertainty.Stated, 0.7, earlier);
            var step = new NewsModelEvent(NewsEventType.Questioning, NewsCertainty.Stated, 0.9, TextCharacters.Head(act, EventQuestions.MaxQuote));
            var a = Person("甲某", anchor);
            var b = shared ? Person("乙某", anchor, step) : Person("乙某", step);
            var read = new NewsModelReadout("fixture", [a, b, Person(ambiguous ? "甲某甲" : "丙某")]);
            List<Support> rows = [new(peerOnly ? "乙某" : "甲某", act, "Questioning", 0.4f)];
            if (conflict) rows.Add(new("甲某", act, "Questioning-Negated", 0.5f));
            return [.. Apply(read, text, rows, (_, _) => fits).Entities[0].Events.Skip(1)];
        }
        const string solo = "乙某遭約談。", split = "乙某等人到場，丙某遭約談。", unrelated = "乙某接受調查。";
        var clipped = "乙某等人均遭約談" + new string('字', 200) + "。";
        if (Trial(start + action) is not [{ Type: NewsEventType.Questioning, Probability: 0.4, Quote: action }] ||
            Trial(start + solo, act: solo).Length != 0 || Trial(start + split, act: split).Length != 0 ||
            Trial(start + clipped, act: clipped).Length != 0 || Trial(start + action, peerOnly: true).Length != 0 ||
            Trial(unrelated + action, earlier: unrelated).Length != 0 || Trial(start + start + action).Length != 0 ||
            Trial(action + start).Length != 0 || Trial(start + "另案偵辦。" + action).Length != 0 ||
            Trial(start + action + action).Length != 0 || Trial(start + action, fits: false).Length != 0 ||
            Trial(start + action, shared: false).Length != 0 || Trial(start + action, ambiguous: true).Length != 0 ||
            Trial(start + action, conflict: true).Length != 0) throw new InvalidDataException();
    }
}
