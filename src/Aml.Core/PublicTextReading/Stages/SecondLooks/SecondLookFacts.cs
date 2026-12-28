using static Aml.Core.PublicTextReading.Stages.SecondLooks.QuoteGrounding;

namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

internal sealed class SecondLookFacts(SecondLookPassages passages, Func<SecondLookQuestion, CancellationToken, Task<SecondLookReply?>> ask)
{
    internal async Task<string?> ProposedFactQuote(StageFact proposed, LegalStage competingStage, CancellationToken ct)
    {
        if (await ReadFact(proposed, ct).ConfigureAwait(false) is not { Answer: "yes", Quote: { } factQuote }) return null;
        return SecondLookGlossary.Fact(competingStage) is not { } competing
            || await ReadFact(competing, ct).ConfigureAwait(false) is { Answer: "no" or "not_stated" } ? factQuote : null;
    }

    private readonly record struct FactValue(string Answer, string? Quote = null);

    private async Task<FactValue?> ReadFact(StageFact fact, CancellationToken ct)
    {
        var first = passages.Retrieve(fact.FirstQuery, passages.JoinedNames, [], ct);
        var answer = await In(first).ConfigureAwait(false);
        return answer is { Answer: "not_stated" } && first is not null
            ? await In(passages.Retrieve(fact.SecondQuery, passages.ReverseNames, first.Indices, ct)).ConfigureAwait(false)
            : answer;

        async Task<FactValue?> In(SecondLookPassages.Passage? passage)
        {
            if (passage is null) return new("not_stated");
            ct.ThrowIfCancellationRequested();
            var reply = await ask(new(SecondLookGlossary.PersonLabel + passages.JoinedNames, fact.Question, passage.Text, Verify: false), ct).ConfigureAwait(false);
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
