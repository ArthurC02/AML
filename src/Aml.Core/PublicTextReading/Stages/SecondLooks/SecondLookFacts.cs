using static Aml.Core.PublicTextReading.Stages.SecondLooks.QuoteGrounding;

namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

/// <summary>The factual questions: the proposed stage's fact, then the competing one's where it has a fact, each on retrieved passages.</summary>
internal static class SecondLookFacts
{
    // The proposed fact's quote when it is read and the competing fact, where it can be asked, is ruled out; else null.
    internal static async Task<string?> ProposedFactQuote(SecondLookRequest request, StageFact fact, SecondLookPassages passages, string names,
        Func<SecondLookQuestion, CancellationToken, Task<SecondLookReply?>> ask, CancellationToken ct)
    {
        if (await ReadFact(fact, passages, names, ask, ct).ConfigureAwait(false) is not { Answer: "yes", Quote: { } factQuote }) return null;
        return SecondLookGlossary.Fact(request.Competing) is not { } competing
            || await ReadFact(competing, passages, names, ask, ct).ConfigureAwait(false) is { Answer: "no" or "not_stated" } ? factQuote : null;
    }

    private readonly record struct FactValue(string Answer, string? Quote = null);

    private static async Task<FactValue?> ReadFact(StageFact fact, SecondLookPassages passages, string names,
        Func<SecondLookQuestion, CancellationToken, Task<SecondLookReply?>> ask, CancellationToken ct)
    {
        var first = passages.Retrieve(fact.FirstQuery, names, [], ct);
        var answer = await In(first).ConfigureAwait(false);
        return answer is { Answer: "not_stated" } && first is not null
            ? await In(passages.Retrieve(fact.SecondQuery, passages.ReverseNames, first.Indices, ct)).ConfigureAwait(false)
            : answer;

        async Task<FactValue?> In(SecondLookPassages.Passage? passage)
        {
            if (passage is null) return new("not_stated");
            ct.ThrowIfCancellationRequested();
            var reply = await ask(new(SecondLookGlossary.PersonLabel + names, fact.Question, passage.Text, Verify: false), ct).ConfigureAwait(false);
            return reply switch
            {
                SecondLookReply.Fact { Answer: "not_stated" } => new("not_stated"),
                SecondLookReply.Fact { Answer: "no" } no when Grounded(no.Quote, passage.Text) => new("no"),
                SecondLookReply.Fact { Answer: "yes" } yes when Grounded(yes.Quote, passage.Text, passages.Names) => new("yes", yes.Quote),
                _ => null,
            };
        }
    }
}
