using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.Stages.SecondLooks.QuoteGrounding;
using static Aml.Core.PublicTextReading.Stages.SecondLooks.SecondLook;
using static Aml.Core.PublicTextReading.Stages.SecondLooks.SecondLookText;

namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

/// <summary>The verification on the original text: the window around the fact's quote, and the reply that confirms the stage.</summary>
internal static class SecondLookVerification
{
    // Asked on the original text around the fact's quote: confirmed only by the person, a fact that happened and a grounded quote.
    internal static async Task<StageReaderResult> Verify(LegalStage proposed, StageFact fact, string factQuote, string text, string names,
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
}
