using static Aml.Core.PublicTextReading.Stages.QuoteGrounding;
using static Aml.Core.PublicTextReading.Stages.SecondLooks.SecondLookAnswers;

namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

internal sealed class SecondLookFacts(SecondLookPassages passages, Func<SecondLookQuestion, Task<SecondLookReply?>> ask)
{
    internal async Task<string?> ProposedFactQuote(SecondLookRequest request)
    {
        if (await ReadFact(SecondLookGlossary.Fact(request.Proposed)!).ConfigureAwait(false) is not { Answer: Yes, Quote: var factQuote }) return null;
        return SecondLookGlossary.Fact(request.Competing) is not { } competing
            || await ReadFact(competing).ConfigureAwait(false) is { Answer: No or NotStated } ? factQuote : null;
    }

    private async Task<SecondLookReply.Fact?> ReadFact(StageFact fact)
    {
        var first = passages.Retrieve(fact.FirstQuery, passages.JoinedNames, []);
        var answer = await In(first).ConfigureAwait(false);
        return answer is { Answer: NotStated } && first is not null
            ? await In(passages.Retrieve(fact.SecondQuery, passages.ReverseNames, first.Indices)).ConfigureAwait(false)
            : answer;

        async Task<SecondLookReply.Fact?> In(SecondLookPassages.Passage? passage)
        {
            if (passage is null) return new(NotStated, "");
            var reply = await ask(new(SecondLookGlossary.PersonLabel + passages.JoinedNames, fact.Question, passage.Text, Verify: false)).ConfigureAwait(false);
            return reply switch
            {
                SecondLookReply.Fact { Answer: NotStated } fact => fact,
                SecondLookReply.Fact { Answer: No } fact when Grounded(fact.Quote, passage.Text) => fact,
                SecondLookReply.Fact { Answer: Yes } fact when Grounded(fact.Quote, passage.Text, passages.Names) => fact,
                _ => null,
            };
        }
    }
}
