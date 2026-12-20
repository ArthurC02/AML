using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.PublicTextReading.NewsModels.CrossSentence;

/// <summary>What the readers' inputs mark in each sentence: the persons named, a trigger by its kind, words of an earlier time, of
/// this case and of a change of subject, and the sentence's case phase (watchlist-and-adverse-information.md#cross-sentence-inputs).</summary>
internal sealed class SentenceMarks
{
    internal const int Open = 1, Close = 2, FirstKind = 6, Then = 24, Now = 25, Shift = 26, OtherPerson = 27, Break = 28, EarlierPhase = 29, LaterPhase = 30;
    internal const int MaxInput = 208;

    internal static readonly string[] Kinds = [.. EventLabels.All.Select(EventLabels.Kind).Distinct()];

    // Only then, now and shift are read; the other groups stay, as a word they match is not then read as one of those.
    internal static readonly Regex Words = new(@"(?<req>聲請|請求|建請|求處|申請|擬將|要求|提請)|(?<neg>並未|尚未|不予|未予|無須|未經|未被|否認|駁回|撤銷|無罪|不得|不服|免予|不應|不受理)|(?<ok>裁定|已經|判決|查獲|宣判|諭知|依法|當場|確定|執行)|(?<then>前案|另案|前科|曾因|曾被|累犯|他案|服刑|出獄|刑滿|曾遭|早年|前曾|曾經)|(?<now>本案|這次|此次|這起|目前|本件)|(?<trial>一審|二審|原審|前審|更審|歷審|原判決)|(?<many>等人|分別|均遭|全案|共同|各自|一併|多人|他們|兩人)|(?<passive>經|遭|被|將|對|予以)|(?<shift>另因|至於|其中|另名|另外|另涉|惟|但|然而)|(?<non>證人|被害人|告訴人|檢察官|辯護人|律師|法官)|(?<actor>被告|嫌犯|主嫌|犯嫌|嫌疑人|嫌犯|受刑人)|(?<later>可上訴|得上訴|若有|若遭|可能|倘若|如果|將會|一旦|將於)");

    private readonly IReadOnlyList<string> lines;
    private readonly IEventEvidenceModels models;

    internal SentenceMarks(IReadOnlyList<string> lines, IReadOnlyList<TaggedEntity> people, IEventEvidenceModels models)
    {
        this.lines = lines;
        this.models = models;
        Phase = CasePhases.Of(lines, people);
        Spans = [.. lines.Select(s => people.SelectMany((p, a) => p.Forms.Distinct().Where(f => f.Length >= 2)
            .SelectMany(f => Regex.Matches(s, Regex.Escape(f), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Select(m => new PersonSpan(a, m.Index, m.Index + m.Length))))
            .OrderBy(t => t.Start).ThenByDescending(t => t.End).ToArray())];
        Tags = [.. lines.Select(Marks)];
    }

    internal IReadOnlyList<string> Lines => lines;
    internal int[] Phase { get; }
    internal PersonSpan[][] Spans { get; }
    internal Dictionary<int, int>[] Tags { get; }

    /// <summary>The tokens of sentence <paramref name="j"/> from <paramref name="from"/> to <paramref name="until"/>, each after the
    /// mark that starts at it, a digit read as unknown.</summary>
    internal IEnumerable<int> Piece(int j, int from, int until)
    {
        var s = lines[j];
        return models.Tokens(s[from..until]).SelectMany(t =>
            (Tags[j].TryGetValue(from + t.Start, out var id) ? new[] { id } : []).Append(char.IsDigit(s[from + t.Start]) ? models.Unknown : t.Id));
    }

    internal static void AppendBody(List<int> v, int[] body, int phase, IEventEvidenceModels models)
    {
        if (phase != 0) v.Add(phase > 0 ? EarlierPhase : LaterPhase);
        int room = MaxInput - v.Count - 1;
        int center = Array.IndexOf(body, Open);
        if (center < 0) center = Array.FindIndex(body, z => z >= FirstKind && z < Then);
        int start = Math.Clamp(center - room / 3, 0, Math.Max(0, body.Length - room));
        v.AddRange(body.Skip(start).Take(room));
        v.Add(models.Separator);
    }

    // A word overrides a trigger at the same place.
    private static Dictionary<int, int> Marks(string s)
    {
        var marks = new Dictionary<int, int>();
        foreach (var (kind, match) in EventTriggers.Placed(s).Where(t => Array.IndexOf(Kinds, t.Type.ToString()) >= 0))
            marks[match.Index] = FirstKind + Array.IndexOf(Kinds, kind.ToString());
        foreach (var m in Words.Matches(s).Where(m => Code(m) > 0)) marks[m.Index] = Code(m);
        return marks;
    }

    private static int Code(Match m) => m.Groups["then"].Success ? Then : m.Groups["now"].Success ? Now : m.Groups["shift"].Success ? Shift : 0;
}
