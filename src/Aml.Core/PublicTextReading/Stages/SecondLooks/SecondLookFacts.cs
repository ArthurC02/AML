using static Aml.Core.PublicTextReading.Stages.QuoteGrounding;

namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

internal sealed class SecondLookFacts(SecondLookPassages passages, Func<SecondLookQuestion, Task<SecondLookReply?>> ask)
{
    internal async Task<string?> ProposedFactQuote(SecondLookRequest request)
    {
        if (await ReadFact(SecondLookGlossary.Fact(request.Proposed)!).ConfigureAwait(false) is not { Answer: "yes", Quote: var factQuote }) return null;
        return SecondLookGlossary.Fact(request.Competing) is not { } competing
            || await ReadFact(competing).ConfigureAwait(false) is { Answer: "no" or "not_stated" } ? factQuote : null;
    }

    private async Task<SecondLookReply.Fact?> ReadFact(StageFact fact)
    {
        var first = passages.Retrieve(fact.FirstQuery, passages.JoinedNames, []);
        var answer = await In(first).ConfigureAwait(false);
        return answer is { Answer: "not_stated" } && first is not null
            ? await In(passages.Retrieve(fact.SecondQuery, passages.ReverseNames, first.Indices)).ConfigureAwait(false)
            : answer;

        async Task<SecondLookReply.Fact?> In(SecondLookPassages.Passage? passage)
        {
            if (passage is null) return new("not_stated", "");
            var reply = await ask(new(SecondLookGlossary.PersonLabel + passages.JoinedNames, fact.Question, passage.Text, Verify: false)).ConfigureAwait(false);
            return reply switch
            {
                SecondLookReply.Fact { Answer: "not_stated" } fact => fact,
                SecondLookReply.Fact { Answer: "no" } fact when Grounded(fact.Quote, passage.Text) => fact,
                SecondLookReply.Fact { Answer: "yes" } fact when Grounded(fact.Quote, passage.Text, passages.Names) => fact,
                _ => null,
            };
        }
    }
}
