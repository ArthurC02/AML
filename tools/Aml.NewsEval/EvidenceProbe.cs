using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

// Experimental model adapter for the fixed text-only development gate.
// It never sees reference owners, events, roles or labels. Keep the model's
// actual probabilities and let the product handle aggregation and court rules.
internal sealed class EvidenceProbe(INewsModel inner) : INewsModel
{
    public string Version => inner.Version;
    public IReadOnlyList<TaggedSpan> Tag(string text) => inner.Tag(text);

    private static readonly Dictionary<string, Regex> Terms = new()
    {
        ["Search"] = new("搜索|搜查|搜捕|搜出|搜得|搜獲|搜扣|查搜|搜身|搜證"),
        ["Arrest"] = new("逮捕|逮獲|緝捕|落網|拘提|緝獲|逮回|抓獲|查獲|拘捕|逮人|抓捕|逮到|緝拿|抓到|到案|拘獲"),
        ["Detention"] = new("收押|羈押|押人|聲押|延押|在押|羈禁|押禁|押解|看守所|禁見|裁押|羈留"),
        ["Bail"] = new("交保|具保|責付|限制出境|限制出海|限制住居|停止羈押|撤銷羈押|獲釋|釋放|假釋|無保請回|保釋|請回|釋回|保證金"),
        ["Confiscation"] = new("沒收|追徵|追繳|沒入|追討|追償|追索|抵償"),
        ["Fine"] = new("罰金|罰款|罰鍰|科罰|科處"),
        ["WantedNotice"] = new("通緝"),
        ["Questioning"] = new("傳訊|訊問|約談|訊後|複訊|詢問|偵訊|調查筆錄|傳喚|聆訊|問話|到案|偵問|應訊|問訊|傳到"),
        ["Investigation"] = new("偵辦|偵查(?![隊佐庭員])|調查(?![局處站官員])|立案"),
        ["Referral"] = new("移送|函送|送辦"),
        ["NonIndictment"] = new("不起訴|緩起訴"),
        ["Indictment"] = new("公訴|起訴|簡易判決|提訴|提告"),
        ["Acquittal"] = new("無罪"),
        ["Conviction"] = new("判處|判刑|徒刑|有罪|拘役"),
        ["Appeal"] = new("上訴|抗告|申訴|再審|發回|救濟|原判決|原審|不服|更審|二審|三審|最高法院|駁回"),
        ["RegulatoryPenalty"] = new("罰鍰|裁罰|核處|糾正|違約金|過怠金|停止買賣|停業")
    };
    private static readonly Regex Requested = new("聲請|請求|請予|請法院|請依法|求處|求刑|建請|請諭知|請宣告|求判|請併|請將|應予|宜予|應依|聲明|主張|請|建議");
    private static readonly Regex Negated = new("不|毋|駁回|撤銷|拒|無|未|免|非|否|廢棄|撤回|改判|撤消|駁斥|禁止|放棄|欠缺|礙難|難以|難認");
    private static readonly Regex Part = new(@"[^，,；;。！？!?\r\n]+");

    private static bool Supported(string label, string sentence)
    {
        var parts = label.Split('-', 2);
        if (!Terms.TryGetValue(parts[0], out var term)) return true;
        var mode = parts.ElementAtOrDefault(1) switch { "Requested" => Requested, "Negated" => Negated, _ => null };
        if (mode is null)
            return parts[0] is not ("Search" or "Arrest" or "Detention" or "Bail" or "Confiscation" or "Fine" or "WantedNotice")
                || term.IsMatch(sentence);
        foreach (Match clause in Part.Matches(sentence))
        {
            var words = term.Matches(clause.Value);
            if (words.Count == 0) continue;
            // Either extreme is enough to witness a disjoint procedure and polarity cue.
            foreach (Match polarity in mode.Matches(clause.Value))
                if (polarity.Index + polarity.Length <= words[^1].Index || words[0].Index + words[0].Length <= polarity.Index)
                    return true;
        }
        return false;
    }

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
        => Filter(pairs, inner.Events(text, pairs));

    internal static IReadOnlyList<IReadOnlyDictionary<string, float>> Filter(
        IReadOnlyList<(string Mention, string Sentence)> pairs, IReadOnlyList<IReadOnlyDictionary<string, float>> scores)
    {
        if (pairs.Count != scores.Count) throw new InvalidDataException();
        var supported = new Dictionary<(string, string), bool>();
        foreach (var ((form, sentence), answers) in pairs.Zip(scores))
            foreach (var (label, p) in answers)
                if (p >= EventAnswers.EventThreshold)
                    supported[(form, label)] = supported.GetValueOrDefault((form, label)) || Supported(label, sentence);
        var rejected = supported.Where(x => !x.Value).ToLookup(x => x.Key.Item1, x => x.Key.Item2);
        if (rejected.Count == 0) return scores;
        var filtered = scores.ToArray();
        for (int i = 0; i < pairs.Count; i++)
        {
            var form = pairs[i].Mention;
            if (!rejected.Contains(form)) continue;
            var copy = scores[i].ToDictionary();
            foreach (var label in rejected[form]) copy.Remove(label);
            filtered[i] = copy;
        }
        return filtered;
    }

    internal static void SelfTest()
    {
        var first = new Dictionary<string, float> { ["Arrest"] = 0.4f, ["Fine"] = 0.25f };
        var second = new Dictionary<string, float> { ["Arrest"] = 0.55f, ["Fine"] = 0.25f };
        var scores = Filter([("甲", "判刑"), ("乙", "逮捕"), ("乙", "另案")], [first, second, first]);
        if (scores[0].ContainsKey("Arrest") || scores[0]["Fine"] != 0.25f ||
            scores[1]["Arrest"] != 0.55f || scores[2]["Arrest"] != 0.4f || first["Arrest"] != 0.4f)
            throw new InvalidDataException();
        if (Supported("Appeal-Negated", "駁回") || Supported("Appeal-Negated", "未到，提起上訴") ||
            !Supported("Appeal-Negated", "上訴駁回") || !Supported("Detention-Requested", "聲請羈押") ||
            Supported("Detention-Requested", "收押") || Supported("Fine", "判刑") ||
            !Supported("Investigation", "另有程序") || !Supported("AssetRestraint", "另有程序"))
            throw new InvalidDataException();
    }
}
