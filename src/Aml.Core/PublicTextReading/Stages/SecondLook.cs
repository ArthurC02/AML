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

        for (var i = 0; i < items.Count; i++)
            if (items[i] is { Classifier: { } a } item && item.LanguageModel == a && item.Rules != a && SecondLookGlossary.Fact(a) is not null)
                plan[i] = new(TextFolding.ForReading(item.Text), forms, a, item.Rules); // text and forms in their reading fold
        return plan;
    }

    internal static void Apply(StageVoteResult[] votes, IReadOnlyList<string> texts, IReadOnlyList<string> names, IReadOnlyList<IStageReader> models)
    {
        if (!Applies(models) || models.SingleOrDefault(m => m.Name == LanguageModel) is not IStageSecondLook replay) return;
        var items = votes.Select((v, i) => new SecondLookItem(texts[i], v.Readers[0].Stage!.Value,
            v.Readers.Single(r => r.Reader == Classifier).Stage, v.Readers.Single(r => r.Reader == LanguageModel).Stage)).ToArray();
        var results = replay.Revisit(items, names);
        if (results.Count != votes.Length) throw new InvalidOperationException("The second look did not replay the same group of votes.");
        for (var i = 0; i < votes.Length; i++)
            if (results[i] is { } result)
            {
                var vote = votes[i];
                votes[i] = vote with
                {
                    Reading = result.Stage is { } stage ? new(stage, StageBasis.SecondLookConfirmed) : vote.Reading,
                    NoAnswer = vote.NoAnswer || result.Outcome == NoAnswer,
                    Readers = [.. vote.Readers, result],
                };
            }
    }

    /// <summary>Read the proposed fact, rule out the competing fact if it can be asked, and verify on the original text.</summary>
    public static async Task<(LegalStage? Proposed, StageReaderResult Entry)> ReadAsync(SecondLookRequest request, IStageEmbedding embedding,
        Func<SecondLookQuestion, CancellationToken, Task<SecondLookReply?>> ask, CancellationToken ct, Action<Exception>? observeFailure = null)
    {
        var fact = SecondLookGlossary.Fact(request.Proposed) ?? throw new ArgumentException("The proposed stage has no fact.", nameof(request));
        var forms = NonBlankForms(request.Names);
        if (forms.Length == 0) return (null, Result(NotConfirmed));
        var text = TextFolding.ForReading(request.Text); // with the forms, in their reading fold: a direct caller reads as the Case does
        LegalStage? proposed = null;
        try
        {
            var passages = new Passages(text, forms, embedding);
            var names = string.Join('、', forms);
            var first = await ReadFact(fact, passages, names, ask, ct).ConfigureAwait(false);
            if (first is not { Answer: "yes", Quote: { } factQuote }) return (null, Result(NotConfirmed));

            if (SecondLookGlossary.Fact(request.Competing) is { } competing
                && await ReadFact(competing, passages, names, ask, ct).ConfigureAwait(false) is not { Answer: "no" or "not_stated" })
                return (null, Result(NotConfirmed));

            proposed = request.Proposed;
            var context = VerificationContext(text, factQuote);
            ct.ThrowIfCancellationRequested();
            var verified = await ask(new(names, fact.Verification, context, Verify: true), ct).ConfigureAwait(false);
            if (verified is not SecondLookReply.Verification { Subject: "yes" or "other_person" or "no", Happened: "happened" or "not_happened" } reply)
                return (proposed, Result(NotConfirmed));
            var quote = string.IsNullOrWhiteSpace(reply.Quote) ? null : reply.Quote;
            var grounded = quote is not null && Grounded(quote, context);
            bool? inArticle = quote is null ? null : grounded || Grounded(quote, text);
            return (proposed, reply is { Subject: "yes", Happened: "happened" } && grounded
                ? Result(Confirmed, request.Proposed, quote, inArticle)
                : Result(NotConfirmed, quote: quote, grounded: inArticle));
        }
#pragma warning disable CA1031 // An unavailable reader never decides a vote; caller cancellation still stops the entire analysis.
        catch (Exception e) when (e is not OutOfMemoryException && !ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            observeFailure?.Invoke(e);
            return (proposed, Result(NoAnswer));
        }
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
            int[] Neighbours(int i) => [.. Enumerable.Range(Math.Max(0, i - 1), Math.Min(_sentences.Length - 1, i + 1) - Math.Max(0, i - 1) + 1)];
            var neighbours = choices.ToDictionary(i => i, Neighbours);
            var inputs = choices.Select(i =>
            {
                var n = neighbours[i];
                return "title: none | text: " + text[_sentences[n[0]].Start.Value.._sentences[n[^1]].End.Value]
                    .ReplaceLineEndings(" ").Replace('\v', ' ');
            }).ToArray();
            var question = "task: search result | query: " + query.Replace("{n}", queryNames, StringComparison.Ordinal);
            var missing = inputs.Append(question).Distinct(StringComparer.Ordinal).Where(s => !_embeddings.ContainsKey(s)).ToArray();
            if (missing.Length > 0)
            {
                var vectors = embedding.Embed(missing, ct);
                if (vectors.Count != missing.Length) throw new InvalidDataException("The stage embedding returned the wrong number of vectors.");
                for (var i = 0; i < missing.Length; i++) _embeddings.Add(missing[i], vectors[i]);
            }
            var ranked = choices.Select((i, j) => (Index: i, Score: Dot(_embeddings[inputs[j]], _embeddings[question])))
                .OrderByDescending(x => x.Score).Select(x => x.Index).ToArray();
            var near = ranked.Where(i => neighbours[i].Any(HasName)).Take(SecondLookGlossary.TopPassages).ToArray();
            var selected = near.Length >= SecondLookGlossary.MinNearName ? near : ranked.Take(SecondLookGlossary.TopPassages).ToArray();
            for (var keep = selected.Length; keep > 0; keep--)
            {
                var included = selected.Take(keep).SelectMany(i => neighbours[i]).Where(i => !exclude.Contains(i)).Distinct().Order().ToArray();
                var passage = new StringBuilder();
                var previous = -1;
                foreach (var i in included)
                {
                    if (previous != -1)
                    {
                        var gap = Trim(text, _sentences[previous].End.Value, _sentences[i].Start.Value);
                        passage.Append(previous + 1 == i && gap.Start.Value == gap.End.Value ? ' ' : '…');
                    }
                    passage.Append(text.AsSpan(_sentences[i]));
                    previous = i;
                }
                var joined = passage.ToString();
                var end = Advance(joined, 0, SecondLookGlossary.MaxPassageChars);
                if (end < joined.Length && keep > 1) continue;
                return new(joined[..end], [.. included]);
            }
            return null;
        }

        private bool HasName(int i)
        {
            var sentence = text.AsSpan(_sentences[i]);
            foreach (var name in names)
                if (sentence.Contains(name, StringComparison.Ordinal)) return true;
            return false;
        }
    }

    private static string VerificationContext(string text, string quote)
    {
        var (compact, offsets) = TextSpacing.RemoveWhiteSpaceAndInformationSeparatorsWithOffsets(TextFolding.ForReading(text));
        foreach (var part in Parts(quote).OrderByDescending(p => CodePointCount(p)))
        {
            var key = Compact(part);
            var match = compact.IndexOf(key, StringComparison.Ordinal);
            if (match < 0) continue;
            var start = offsets[match];
            var last = Retreat(text, offsets[match + key.Length - 1] + 1);
            var left = start;
            var right = last;
            var final = Retreat(text, text.Length);
            for (var i = 0; i < SecondLookGlossary.ContextSentences; i++)
            {
                while (left > 0 && !TextCharacters.IsSentenceOrLineEnd(text[left - 1])) left--;
                if (left > 0) left--;
                while (right < final && !TextCharacters.IsSentenceOrLineEnd(text[right])) right++;
                if (right < final) right++;
            }
            var context = text[Trim(text, left, Advance(text, right, 1))];
            if (Advance(context, 0, SecondLookGlossary.MaxContextChars) == context.Length) return context;

            // The frozen crop offsets the stripped window using the midpoint in the unstripped text.
            var center = CodePointCount(text.AsSpan(left, start - left)) + CodePointCount(text.AsSpan(start, last - start)) / 2;
            var from = Advance(context, 0, Math.Max(0, center - SecondLookGlossary.ContextCentre));
            return context[from..Advance(context, from, SecondLookGlossary.MaxContextChars)];
        }
        return "";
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

        var (compact, offsets) = TextSpacing.RemoveWhiteSpaceAndInformationSeparatorsWithOffsets(TextFolding.ForReading(text));
        var byName = false;
        foreach (var key in keys)
        {
            var match = compact.IndexOf(key, StringComparison.Ordinal);
            if (match < 0) return false;
            if (!byName) byName = NearName(text, offsets[match], offsets[match + key.Length - 1], names);
        }
        return byName;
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

    private static IEnumerable<Range> Sentences(string text)
    {
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && !TextCharacters.IsLineBreak(text[i]) && !TextCharacters.IsSentenceEnd(text[i])) continue;
            var end = i < text.Length && !TextCharacters.IsLineBreak(text[i]) ? i + 1 : i;
            var piece = Trim(text, start, end);
            if (piece.End.Value > piece.Start.Value) yield return piece;
            start = i + 1;
        }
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
