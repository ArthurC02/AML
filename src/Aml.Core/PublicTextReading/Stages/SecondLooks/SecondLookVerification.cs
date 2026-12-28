using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.Stages.SecondLooks.QuoteGrounding;
using static Aml.Core.PublicTextReading.Stages.SecondLooks.SecondLook;
using static Aml.Core.PublicTextReading.Stages.SecondLooks.SecondLookText;

namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

internal sealed class SecondLookVerification(SecondLookPassages passages, Func<SecondLookQuestion, CancellationToken, Task<SecondLookReply?>> ask)
{
    internal async Task<StageReaderResult> Verify(LegalStage proposed, string factQuote, CancellationToken ct)
    {
        var context = VerificationContext(passages.Text, factQuote);
        ct.ThrowIfCancellationRequested();
        var verified = await ask(new(passages.JoinedNames, SecondLookGlossary.Fact(proposed)!.Verification, context, Verify: true), ct).ConfigureAwait(false);
        if (verified is not SecondLookReply.Verification { Subject: "yes" or "other_person" or "no", Happened: "happened" or "not_happened" } reply)
            return Result(NotConfirmed);
        var quote = string.IsNullOrWhiteSpace(reply.Quote) ? null : reply.Quote;
        var grounded = quote is not null && Grounded(quote, context);
        bool? inArticle = quote is null ? null : grounded || Grounded(quote, passages.Text);
        var entry = reply is { Subject: "yes", Happened: "happened" } && grounded ? Result(Confirmed) with { Stage = proposed } : Result(NotConfirmed);
        return entry with { Quote = quote, QuoteInText = inArticle };
    }

    private static string VerificationContext(string text, string quote)
    {
        var (compact, offsets) = TextSpacing.RemoveWhiteSpaceAndInformationSeparatorsWithOffsets(TextFolding.ForReading(text));
        var (key, match) = Parts(quote).OrderByDescending(p => CodePointCount(p)).Select(Compact)
            .Select(k => (Key: k, At: compact.IndexOf(k, StringComparison.Ordinal))).FirstOrDefault(k => k.At >= 0);
        return key is null ? "" : ContextAround(text, offsets[match], Retreat(text, offsets[match + key.Length - 1] + 1));
    }

    private static string ContextAround(string text, int start, int last)
    {
        var left = start;
        var right = last;
        var final = Retreat(text, text.Length);
        for (var i = 0; i < SecondLookGlossary.ContextSentences; i++) (left, right) = (SentenceBefore(text, left), SentenceAfter(text, right, final));
        var context = text[Trim(text, left, Advance(text, right, 1))];
        if (Advance(context, 0, SecondLookGlossary.MaxContextChars) == context.Length) return context;

        var center = CodePointCount(text.AsSpan(left, start - left)) + CodePointCount(text.AsSpan(start, last - start)) / 2;
        var from = Advance(context, 0, Math.Max(0, center - SecondLookGlossary.ContextCentre));
        return context[from..Advance(context, from, SecondLookGlossary.MaxContextChars)];
    }

    private static int SentenceBefore(string text, int left)
    {
        while (left > 0 && !TextCharacters.IsSentenceOrLineEnd(text[left - 1])) left--;
        return left > 0 ? left - 1 : left;
    }

    private static int SentenceAfter(string text, int right, int final)
    {
        while (right < final && !TextCharacters.IsSentenceOrLineEnd(text[right])) right++;
        return right < final ? right + 1 : right;
    }
}
