using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Aml.Infra.PublicTextReading.Models;

/// <summary>The person-stage classifier (watchlist-and-adverse-information.md#three-readers). The input is built exactly as
/// the training code built it (prep_stage.py row(), train_stage.py ids()).</summary>
public sealed partial class OnnxStageClassifier : IStageReader, IDisposable
{
    private const int HeadChars = 60, MaxNameTokens = 32, MinFormChars = 2;
    private const long OpenMark = 1, CloseMark = 2; // [unused1], [unused2]
    internal const string Open = "[unused1]", Close = "[unused2]";
    private readonly InferenceSession session;
    private readonly BertWordPiece tokenizer;
    private readonly LegalStage[] labels;
    private readonly int maxLength;

    public OnnxStageClassifier(string directory)
    {
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "labels.json")));
        labels = [.. config.RootElement.GetProperty("labels").EnumerateArray().Select(l => Enum.Parse<LegalStage>(l.GetString()!, ignoreCase: true))];
        maxLength = config.RootElement.GetProperty("max_length").GetInt32();
        tokenizer = new BertWordPiece(Path.Combine(directory, "vocab.txt"));
        session = new InferenceSession(Path.Combine(directory, "model.onnx"), Options());
    }

    /// Half the cores, idle threads sleeping: the fastest setting measured (watchlist-and-adverse-information.md#three-readers).
    internal static SessionOptions Options()
    {
        var options = new SessionOptions { IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount / 2) };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        return options;
    }

    public string Name => StageReaderNames.Classifier;

    /// <summary>Every run gives a label; a failure throws, and the vote takes it as a missing answer.</summary>
    public StageAnswer? Read(string text, IReadOnlyList<string> names)
    {
        // The training text was NFKC-normalised per character (prep.normalise), as OnnxNewsModel does.
        var normalized = OnnxNewsModel.Normalize(text);
        var forms = names.Select(n => OnnxNewsModel.Normalize(n)).Where(f => f.EnumerateRunes().Count() >= MinFormChars).Distinct(StringComparer.Ordinal).ToList();
        var name = forms.Count > 0 ? forms[0] : names.Count > 0 ? OnnxNewsModel.Normalize(names[0]) : "";
        var budget = maxLength - 3 - Math.Min(MaxNameTokens, Encode(name).Count);
        var evidence = Evidence(normalized, forms, budget, s => Encode(s).Count, s => NamesAPerson(s, forms));
        return new(Classify(name, evidence));
    }

    internal LegalStage Classify(string name, string evidence)
    {
        var (ids, types) = Ids(name, evidence);
        var shape = new[] { 1, ids.Length };
        var mask = new long[ids.Length];
        Array.Fill(mask, 1L);
        using var results = session.Run(
        [
            NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(ids, shape)),
            NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(mask, shape)),
            NamedOnnxValue.CreateFromTensor("token_type_ids", new DenseTensor<long>(types, shape)),
        ]);
        var logits = results[0].AsEnumerable<float>().ToArray();
        if (logits.Length != labels.Length) throw new InvalidDataException("Stage logits differ from labels.json");
        var best = 0;
        for (var i = 1; i < logits.Length; i++) best = logits[i] > logits[best] ? i : best;
        return labels[best];
    }

    /// <summary>train_stage.py ids(): the name at most 32 tokens, the evidence cut to the rest of max_length.</summary>
    internal (long[] Ids, long[] Types) Ids(string name, string evidence)
    {
        var nameIds = Encode(name).Take(MaxNameTokens).ToList();
        var evidenceIds = Encode(evidence).Take(maxLength - 3 - nameIds.Count);
        long[] ids = [tokenizer.Classification, .. nameIds, tokenizer.Separator, .. evidenceIds, tokenizer.Separator];
        var types = new long[ids.Length];
        for (var i = nameIds.Count + 2; i < ids.Length; i++) types[i] = 1;
        return (ids, types);
    }

    /// <summary>train_stage.py enc(): each marker one id, the text between markers tokenized piece by piece.</summary>
    internal List<long> Encode(string s)
    {
        var ids = new List<long>();
        foreach (var piece in Marker().Split(s)) AddPiece(ids, piece);
        return ids;
    }

    private void AddPiece(List<long> ids, string piece)
    {
        if (piece == Open) ids.Add(OpenMark);
        else if (piece == Close) ids.Add(CloseMark);
        else if (piece.Length > 0) ids.AddRange(tokenizer.Encode(piece).Select(t => (long)t.Id));
    }

    /// <summary>prep_stage.py row(). The one difference from training: whether the next sentence names a person was asked of
    /// the annotated persons; at run time nobody is annotated, so <paramref name="namesAPerson"/> stands in.</summary>
    internal static string Evidence(string text, IReadOnlyList<string> forms, int budget, Func<string, int> tokens, Func<string, bool> namesAPerson)
    {
        var sentences = Sentences(text);
        var keep = KeptSentences(text, sentences, forms, namesAPerson);
        var head = CharsOfRunes(text, HeadChars);
        var units = new List<(int Start, int End)> { (0, head) };
        units.AddRange(keep.Select(i => sentences[i]).Where(s => s.End > head).Select(s => (Math.Max(s.Start, head), s.End)));
        var marks = Marks(text, forms);
        var pieces = units.Select(u => Render(text, u, marks)).ToList();
        var lengths = pieces.Select(p => tokens(p) + 1).ToList();
        var chosen = Enumerable.Range(0, units.Count).ToList();
        if (lengths.Sum() > budget) chosen = WithinBudget(lengths, budget);
        return Joined(text, units, pieces, chosen);
    }

    // Each sentence naming a form, and the sentence after it unless that one names a person.
    private static SortedSet<int> KeptSentences(string text, List<(int Start, int End)> sentences, IReadOnlyList<string> forms, Func<string, bool> namesAPerson)
    {
        var own = sentences.Select(s => forms.Any(f => text.AsSpan(s.Start, s.End - s.Start).Contains(f, StringComparison.Ordinal))).ToList();
        var keep = new SortedSet<int>();
        for (var i = 0; i < sentences.Count; i++) KeepOwnSentence(text, sentences, i, own[i], namesAPerson, keep);
        return keep;
    }

    private static void KeepOwnSentence(string text, List<(int Start, int End)> sentences, int i, bool own, Func<string, bool> namesAPerson, SortedSet<int> keep)
    {
        if (!own) return;
        keep.Add(i);
        if (i + 1 < sentences.Count && !namesAPerson(text[sentences[i + 1].Start..sentences[i + 1].End])) keep.Add(i + 1);
    }

    // The chosen pieces in order; a gap between units is a space where the text skipped is blank, else an ellipsis.
    private static string Joined(string text, List<(int Start, int End)> units, List<string> pieces, List<int> chosen)
    {
        var evidence = new StringBuilder();
        int? previous = null;
        foreach (var i in chosen)
        {
            evidence.Append(previous is { } p && units[i].Start > units[p].End ? Gap(text, units[p].End, units[i].Start) : "");
            evidence.Append(pieces[i]);
            previous = i;
        }
        return evidence.ToString();
    }

    private static string Gap(string text, int from, int to) => string.IsNullOrWhiteSpace(text[from..to]) ? " " : "…";

    internal static List<int> WithinBudget(List<int> lengths, int budget)
    {
        List<int> chosen = [0];
        var used = lengths[0];
        for (var i = 1; i < lengths.Count && used + lengths[i] <= 0.6 * budget; i++)
        {
            chosen.Add(i); used += lengths[i];
        }
        var tail = new List<int>();
        for (var i = lengths.Count - 1; i > chosen[^1] && used + lengths[i] <= budget; i--)
        {
            tail.Insert(0, i); used += lengths[i];
        }
        chosen.AddRange(tail);
        return chosen;
    }

    /// <summary>The run-time stand-in for "a form of an annotated person": a Profile form, or an accused's name (被告王大同).</summary>
    internal static bool NamesAPerson(string sentence, IReadOnlyList<string> forms) =>
        forms.Any(f => sentence.Contains(f, StringComparison.Ordinal))
        || Accused().Matches(sentence).Any(m => Aml.Core.PublicTextReading.Stages.StageText.IsCommonSurname(m.Groups["surname"].Value[0]));

    // prep_stage.py SENT.
    private static List<(int Start, int End)> Sentences(string text)
    {
        var sentences = new List<(int, int)>();
        var i = 0;
        while (i < text.Length) i = text[i] == '\n' ? i + 1 : ReadSentence(text, i, sentences);
        return sentences;
    }

    // The sentence from start up to a line end (not taken) or past a sentence end, added unless blank: where it ends.
    private static int ReadSentence(string text, int start, List<(int, int)> sentences)
    {
        var i = start;
        while (i < text.Length && text[i] != '\n' && !TextCharacters.IsSentenceEnd(text[i])) i++;
        if (i < text.Length && TextCharacters.IsSentenceEnd(text[i])) i++;
        if (!string.IsNullOrWhiteSpace(text[start..i])) sentences.Add((start, i));
        return i;
    }

    // prep_stage.py spans().
    private static List<(int Start, int End)> Marks(string text, IReadOnlyList<string> forms)
    {
        var candidates = new List<(int Start, int End)>();
        foreach (var f in forms) AddOccurrences(text, f, candidates);
        var taken = new List<(int Start, int End)>();
        foreach (var c in candidates.OrderByDescending(c => c.End - c.Start).ThenBy(c => c.Start)) TakeUnlessOverlapping(taken, c);
        return [.. taken.OrderBy(t => t.Start)];
    }

    private static void AddOccurrences(string text, string form, List<(int Start, int End)> spans)
    {
        for (var at = text.IndexOf(form, StringComparison.Ordinal); at >= 0; at = text.IndexOf(form, at + 1, StringComparison.Ordinal))
            spans.Add((at, at + form.Length));
    }

    private static void TakeUnlessOverlapping(List<(int Start, int End)> taken, (int Start, int End) c)
    {
        if (!taken.Any(t => c.Start < t.End && t.Start < c.End)) taken.Add(c);
    }

    private static string Render(string text, (int Start, int End) unit, List<(int Start, int End)> marks)
    {
        var b = new StringBuilder();
        var at = unit.Start;
        foreach (var (s, e) in marks.Where(m => unit.Start <= m.Start && m.End <= unit.End))
        {
            b.Append(text, at, s - at).Append(Open).Append(text, s, e - s).Append(Close);
            at = e;
        }
        return b.Append(text, at, unit.End - at).ToString();
    }

    // The UTF-16 length of the first n code points (Python counts code points).
    private static int CharsOfRunes(string text, int n)
    {
        var at = 0;
        var runes = text.EnumerateRunes();
        while (n-- != 0 && runes.MoveNext()) at += runes.Current.Utf16SequenceLength;
        return at;
    }

    [GeneratedRegex(@"(\[unused[12]\])")]
    private static partial Regex Marker();

    [GeneratedRegex(@"(?:被告|嫌犯|犯嫌|嫌疑人|嫌疑犯)\s*(?<surname>\p{IsCJKUnifiedIdeographs})")]
    private static partial Regex Accused();

    public void Dispose() => session.Dispose();
}
