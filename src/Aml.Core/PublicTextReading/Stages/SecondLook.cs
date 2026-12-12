using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel;

namespace Aml.Core.PublicTextReading.Stages;

/// <summary>After the vote: only the measured classifier/LLM split can be resolved by grounded facts and verification.</summary>
public static partial class SecondLook
{
    internal const string Pattern = "CLASSIFIER_LLM";
    internal const string Confirmed = "CONFIRMED";
    internal const string NotConfirmed = "NOT_CONFIRMED";
    internal const string NoAnswer = "NO_ANSWER";
    private const string Classifier = StageReaderNames.Classifier;
    private const string LanguageModel = StageReaderNames.LanguageModel;

    /// <summary>Whether the configured models are the pair the second look resolves: two, the classifier among them.</summary>
    public static bool Applies(IReadOnlyList<IStageReader> models) => models.Count == 2 && models.Any(m => m.Name == Classifier);

    /// <summary>Plan questions only after all of the person's first votes are in, preserving any already decided stage.</summary>
    public static IReadOnlyList<SecondLookRequest?> Plan(IReadOnlyList<SecondLookItem> items, IReadOnlyList<string> names)
    {
        var plan = new SecondLookRequest?[items.Count];
        var forms = NonBlankForms(names);
        if (forms.Length == 0 || forms.Any(n => n.Any(TextCharacters.IsLineBreak))) return plan;
        var votes = items.Select(i => StageVote.Decide(new(i.Rules, null), [i.Classifier, i.LanguageModel])).ToArray();
        if (votes.Any(v => v.Missing || v.Stage != LegalStage.Unknown)) return plan;

        for (var i = 0; i < items.Count; i++) plan[i] = Question(items[i], forms);
        return plan;
    }

    // Only the measured split: the two models agree on a stage with a fact, against the rules.
    private static SecondLookRequest? Question(SecondLookItem item, string[] forms) =>
        item is { Classifier: { } a } && item.LanguageModel == a && item.Rules != a && SecondLookGlossary.Fact(a) is not null
            ? new(TextFolding.ForReading(item.Text), forms, a, item.Rules) // text and forms in their reading fold
            : null;

    internal static void Apply(StageVoteResult[] votes, IReadOnlyList<string> texts, IReadOnlyList<string> names, IReadOnlyList<IStageReader> models)
    {
        if (!Applies(models) || models.SingleOrDefault(m => m.Name == LanguageModel) is not IStageSecondLook replay) return;
        var items = votes.Select((v, i) => new SecondLookItem(texts[i], v.Readers[0].Stage!.Value,
            v.Readers.Single(r => r.Reader == Classifier).Stage, v.Readers.Single(r => r.Reader == LanguageModel).Stage)).ToArray();
        var results = replay.Revisit(items, names);
        if (results.Count != votes.Length) throw new InvalidOperationException("The second look did not replay the same group of votes.");
        for (var i = 0; i < votes.Length; i++) votes[i] = results[i] is { } result ? Revisited(votes[i], result) : votes[i];
    }

    private static StageVoteResult Revisited(StageVoteResult vote, StageReaderResult result) => vote with
    {
        Reading = result.Stage is { } stage ? new(stage, StageBasis.SecondLookConfirmed) : vote.Reading,
        NoAnswer = vote.NoAnswer || result.Outcome == NoAnswer,
        Readers = [.. vote.Readers, result],
    };

    /// <summary>Read the proposed fact, rule out the competing fact if it can be asked, and verify on the original text.</summary>
    public static async Task<(LegalStage? Proposed, StageReaderResult Entry)> ReadAsync(SecondLookRequest request, IStageEmbedding embedding,
        Func<SecondLookQuestion, CancellationToken, Task<SecondLookReply?>> ask, CancellationToken ct, Action<Exception>? observeFailure = null)
    {
        var fact = SecondLookGlossary.Fact(request.Proposed) ?? throw new ArgumentException("The proposed stage has no fact.", nameof(request));
        var forms = NonBlankForms(request.Names);
        if (forms.Length == 0) return (null, Result(NotConfirmed));
        var text = TextFolding.ForReading(request.Text); // with the forms, in their reading fold: a direct caller reads as the Case does
        var names = string.Join('、', forms);
        LegalStage? proposed = null;
        try
        {
            var factQuote = await ProposedFactQuote(request, fact, new Passages(text, forms, embedding), names, ask, ct).ConfigureAwait(false);
            proposed = factQuote is null ? null : request.Proposed;
            return factQuote is null ? (null, Result(NotConfirmed)) : (proposed, await Verify(request.Proposed, fact, factQuote, text, names, ask, ct).ConfigureAwait(false));
        }
#pragma warning disable CA1031 // An unavailable reader never decides a vote; caller cancellation still stops the entire analysis.
        catch (Exception e) when (e is not OutOfMemoryException && !ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            observeFailure?.Invoke(e);
            return (proposed, Result(NoAnswer));
        }
    }

    // The proposed fact's quote when it is read and the competing fact, where it can be asked, is ruled out; else null.
    private static async Task<string?> ProposedFactQuote(SecondLookRequest request, StageFact fact, Passages passages, string names,
        Func<SecondLookQuestion, CancellationToken, Task<SecondLookReply?>> ask, CancellationToken ct)
    {
        if (await ReadFact(fact, passages, names, ask, ct).ConfigureAwait(false) is not { Answer: "yes", Quote: { } factQuote }) return null;
        return SecondLookGlossary.Fact(request.Competing) is not { } competing
            || await ReadFact(competing, passages, names, ask, ct).ConfigureAwait(false) is { Answer: "no" or "not_stated" } ? factQuote : null;
    }

    // Asked on the original text around the fact's quote: confirmed only by the person, a fact that happened and a grounded quote.
    private static async Task<StageReaderResult> Verify(LegalStage proposed, StageFact fact, string factQuote, string text, string names,
        Func<SecondLookQuestion, CancellationToken, Task<SecondLookReply?>> ask, CancellationToken ct)
    {
        var context = VerificationContext(text, factQuote);
        ct.ThrowIfCancellationRequested();
        var verified = await ask(new(names, fact.Verification, context, Verify: true), ct).ConfigureAwait(false);
        if (verified is not SecondLookReply.Verification { Subject: "yes" or "other_person" or "no", Happened: "happened" or "not_happened" } reply)
            return Result(NotConfirmed);
        var quote = string.IsNullOrWhiteSpace(reply.Quote) ? null : reply.Quote;
        var grounded = quote is not null && Grounded(quote, context);
        bool? inArticle = quote is null ? null : grounded || Grounded(quote, text);
        return reply is { Subject: "yes", Happened: "happened" } && grounded
            ? Result(Confirmed, proposed, quote, inArticle)
            : Result(NotConfirmed, quote: quote, grounded: inArticle);
    }

    private static StageReaderResult Result(string outcome, LegalStage? stage = null, string? quote = null, bool? grounded = null) =>
        new(StageReaderNames.SecondLook, stage, Quote: quote, QuoteInText: grounded, Pattern: Pattern, Outcome: outcome);

    private readonly record struct FactValue(string Answer, string? Quote = null);

    private static async Task<FactValue?> ReadFact(StageFact fact, Passages passages, string names,
        Func<SecondLookQuestion, CancellationToken, Task<SecondLookReply?>> ask, CancellationToken ct)
    {
        var first = passages.Retrieve(fact.FirstQuery, names, [], ct);
        var answer = await In(first).ConfigureAwait(false);
        return answer is { Answer: "not_stated" } && first is not null
            ? await In(passages.Retrieve(fact.SecondQuery, passages.ReverseNames, first.Indices, ct)).ConfigureAwait(false)
            : answer;

        async Task<FactValue?> In(Passage? passage)
        {
            if (passage is null) return new("not_stated");
            ct.ThrowIfCancellationRequested();
            var reply = await ask(new("1：" + names, fact.Question, passage.Text, Verify: false), ct).ConfigureAwait(false);
            return reply switch
            {
                SecondLookReply.Fact { Answer: "not_stated" } => new("not_stated"),
                SecondLookReply.Fact { Answer: "no" } no when Grounded(no.Quote, passage.Text) => new("no"),
                SecondLookReply.Fact { Answer: "yes" } yes when Grounded(yes.Quote, passage.Text, passages.Names) => new("yes", yes.Quote),
                _ => null,
            };
        }
    }

    private sealed record Passage(string Text, HashSet<int> Indices);

    private sealed class Passages(string text, IReadOnlyList<string> names, IStageEmbedding embedding)
    {
        private readonly Range[] _sentences = Sentences(text).ToArray();
        private readonly Dictionary<string, float[]> _embeddings = new(StringComparer.Ordinal);

        public IReadOnlyList<string> Names => names;
        public string ReverseNames => string.Join('、', names.Reverse());

        public Passage? Retrieve(string query, string queryNames, HashSet<int> exclude, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var choices = Enumerable.Range(0, _sentences.Length).Where(i => !exclude.Contains(i)).ToArray();
            if (choices.Length == 0) return null;
            // Exclusion affects selection and rendering, not the measured sentence vectors or name proximity.
            var neighbours = choices.ToDictionary(i => i, Neighbours);
            var inputs = choices.Select(i => Input(neighbours[i])).ToArray();
            var question = "task: search result | query: " + query.Replace("{n}", queryNames, StringComparison.Ordinal);
            Embed(inputs.Append(question), ct);
            var ranked = choices.Select((i, j) => (Index: i, Score: Dot(_embeddings[inputs[j]], _embeddings[question])))
                .OrderByDescending(x => x.Score).Select(x => x.Index).ToArray();
            var near = ranked.Where(i => neighbours[i].Any(HasName)).Take(SecondLookGlossary.TopPassages).ToArray();
            var selected = near.Length >= SecondLookGlossary.MinNearName ? near : ranked.Take(SecondLookGlossary.TopPassages).ToArray();
            Passage? passage = null;
            for (var keep = selected.Length; keep > 0 && passage is null; keep--) passage = Fitting(selected, keep, neighbours, exclude);
            return passage;
        }

        private int[] Neighbours(int i) => [.. Enumerable.Range(Math.Max(0, i - 1), Math.Min(_sentences.Length - 1, i + 1) - Math.Max(0, i - 1) + 1)];

        private string Input(int[] neighbours) =>
            "title: none | text: " + text[_sentences[neighbours[0]].Start.Value.._sentences[neighbours[^1]].End.Value].ReplaceLineEndings(" ").Replace('\v', ' ');

        private void Embed(IEnumerable<string> inputs, CancellationToken ct)
        {
            var missing = inputs.Distinct(StringComparer.Ordinal).Where(s => !_embeddings.ContainsKey(s)).ToArray();
            if (missing.Length == 0) return;
            var vectors = embedding.Embed(missing, ct);
            if (vectors.Count != missing.Length) throw new InvalidDataException("The stage embedding returned the wrong number of vectors.");
            for (var i = 0; i < missing.Length; i++) _embeddings.Add(missing[i], vectors[i]);
        }

        // The first keep selected sentences with their neighbours, if they fit; the first alone is cut to fit.
        private Passage? Fitting(int[] selected, int keep, Dictionary<int, int[]> neighbours, HashSet<int> exclude)
        {
            var included = selected.Take(keep).SelectMany(i => neighbours[i]).Where(i => !exclude.Contains(i)).Distinct().Order().ToArray();
            var joined = Joined(included);
            var end = Advance(joined, 0, SecondLookGlossary.MaxPassageChars);
            return end < joined.Length && keep > 1 ? null : new(joined[..end], [.. included]);
        }

        private string Joined(int[] included)
        {
            var passage = new StringBuilder();
            var previous = -1;
            foreach (var i in included)
            {
                passage.Append(Gap(previous, i)).Append(text.AsSpan(_sentences[i]));
                previous = i;
            }
            return passage.ToString();
        }

        // Adjacent sentences with nothing between them join with a space; any other gap is marked.
        private string Gap(int previous, int next) =>
            previous == -1 ? ""
            : previous + 1 == next && Trim(text, _sentences[previous].End.Value, _sentences[next].Start.Value) is var gap && gap.Start.Value == gap.End.Value ? " "
            : "…";

        private bool HasName(int i)
        {
            var sentence = text.AsSpan(_sentences[i]);
            var n = 0;
            while (n < names.Count && !sentence.Contains(names[n], StringComparison.Ordinal)) n++;
            return n < names.Count;
        }
    }

    private static string VerificationContext(string text, string quote)
    {
        var (compact, offsets) = TextSpacing.RemoveWhiteSpaceAndInformationSeparatorsWithOffsets(TextFolding.ForReading(text));
        // The longest part of the quote found in the text.
        var (key, match) = Parts(quote).OrderByDescending(p => CodePointCount(p)).Select(Compact)
            .Select(k => (Key: k, At: compact.IndexOf(k, StringComparison.Ordinal))).FirstOrDefault(k => k.At >= 0);
        return key is null ? "" : ContextAround(text, offsets[match], Retreat(text, offsets[match + key.Length - 1] + 1));
    }

    // The sentences around text[start..last], cropped to the longest context the verification is asked on.
    private static string ContextAround(string text, int start, int last)
    {
        var left = start;
        var right = last;
        var final = Retreat(text, text.Length);
        for (var i = 0; i < SecondLookGlossary.ContextSentences; i++) (left, right) = (SentenceBefore(text, left), SentenceAfter(text, right, final));
        var context = text[Trim(text, left, Advance(text, right, 1))];
        if (Advance(context, 0, SecondLookGlossary.MaxContextChars) == context.Length) return context;

        // The frozen crop offsets the stripped window using the midpoint in the unstripped text.
        var center = CodePointCount(text.AsSpan(left, start - left)) + CodePointCount(text.AsSpan(start, last - start)) / 2;
        var from = Advance(context, 0, Math.Max(0, center - SecondLookGlossary.ContextCentre));
        return context[from..Advance(context, from, SecondLookGlossary.MaxContextChars)];
    }

    // Back to the end of the sentence before, and past it.
    private static int SentenceBefore(string text, int left)
    {
        while (left > 0 && !TextCharacters.IsSentenceOrLineEnd(text[left - 1])) left--;
        return left > 0 ? left - 1 : left;
    }

    // On to the end of this sentence, and past it.
    private static int SentenceAfter(string text, int right, int final)
    {
        while (right < final && !TextCharacters.IsSentenceOrLineEnd(text[right])) right++;
        return right < final ? right + 1 : right;
    }

    internal static bool Grounded(string quote, string text, IReadOnlyList<string>? names = null)
    {
        var parts = Parts(quote);
        if (parts.Length < 2) parts = [quote];
        var keys = parts.Select(Compact).ToArray();
        if (keys.Any(k => k.Length == 0)) return false;
        if (names is null)
        {
            var content = Compact(text);
            return keys.All(k => content.Contains(k, StringComparison.Ordinal));
        }

        // Every part is in the text, and one of them near a name.
        var (compact, offsets) = TextSpacing.RemoveWhiteSpaceAndInformationSeparatorsWithOffsets(TextFolding.ForReading(text));
        var matches = Array.ConvertAll(keys, k => compact.IndexOf(k, StringComparison.Ordinal));
        return Array.IndexOf(matches, -1) < 0
            && Enumerable.Range(0, keys.Length).Any(i => NearName(text, offsets[matches[i]], offsets[matches[i] + keys[i].Length - 1], names));
    }

    private static bool NearName(string text, int start, int end, IReadOnlyList<string> names)
    {
        int Left(int i)
        {
            while (i > 0 && !IsPassageEnd(text[i - 1])) i--;
            return i;
        }
        int Right(int i)
        {
            while (i < text.Length - 1 && !IsPassageEnd(text[i])) i++;
            return i;
        }
        var left = Left(start);
        var right = Right(end);
        if (left > 0) left = Left(left - 1);
        if (right < text.Length - 1) right = Right(right + 1);
        var span = Compact(text[left..(right + 1)]);
        return names.Any(n => span.Contains(Compact(n), StringComparison.Ordinal));
    }

    private static string[] Parts(string quote) => [.. Ellipsis().Split(quote).Where(p => p.Any(c => !TextCharacters.IsWhiteSpaceOrInformationSeparator(c)))];

    // The forms as searched in read text.
    private static string[] NonBlankForms(IReadOnlyList<string> names) =>
        [.. names.Where(n => n.Any(c => !TextCharacters.IsWhiteSpaceOrInformationSeparator(c))).Select(TextFolding.ForReading)];

    // A quote and the text it is grounded in are compared through the reading fold: a model may quote either form.
    private static string Compact(string s) => TextSpacing.RemoveWhiteSpaceAndInformationSeparators(TextFolding.ForReading(s));

    private static IEnumerable<Range> Sentences(string text) => Pieces(text).Where(p => p.End.Value > p.Start.Value);

    // A sentence end stays with its sentence, a line break with neither; blank pieces too.
    private static IEnumerable<Range> Pieces(string text)
    {
        for (var start = 0; start <= text.Length;)
        {
            var i = PieceEnd(text, start);
            yield return Trim(text, start, i < text.Length && !TextCharacters.IsLineBreak(text[i]) ? i + 1 : i);
            start = i + 1;
        }
    }

    // The first line break or sentence end at or after start; the text's length when there is none.
    private static int PieceEnd(string text, int start)
    {
        while (start < text.Length && !TextCharacters.IsLineBreak(text[start]) && !TextCharacters.IsSentenceEnd(text[start])) start++;
        return start;
    }

    private static bool IsPassageEnd(char c) => TextCharacters.IsSentenceOrLineEnd(c) || c == '…';

    private static Range Trim(string text, int start, int end)
    {
        while (start < end && TextCharacters.IsWhiteSpaceOrInformationSeparator(text[start])) start++;
        while (end > start && TextCharacters.IsWhiteSpaceOrInformationSeparator(text[end - 1])) end--;
        return start..end;
    }

    private static int CodePointCount(ReadOnlySpan<char> text)
    {
        var count = 0;
        foreach (var _ in text.EnumerateRunes()) count++;
        return count;
    }

    private static int Advance(string text, int start, int count)
    {
        while (count-- > 0 && start < text.Length) start += char.IsSurrogatePair(text, start) ? 2 : 1;
        return start;
    }

    private static int Retreat(string text, int end) => end - (end > 1 && char.IsSurrogatePair(text, end - 2) ? 2 : 1);

    private static float Dot(float[] a, float[] b)
    {
        if (a.Length != b.Length) throw new InvalidDataException("The stage embedding returned vectors of different dimensions.");
        var sum = 0f;
        for (var i = 0; i < a.Length; i++) sum += a[i] * b[i];
        return sum;
    }

    [GeneratedRegex(@"(?:\.{3}|…|⋯)")]
    private static partial Regex Ellipsis();
}
