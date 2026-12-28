using Aml.Core.PublicTextReading.Stages.Rules;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

public static class SecondLook
{
    internal const string Pattern = "CLASSIFIER_LLM";
    internal const string Confirmed = "CONFIRMED";
    internal const string NotConfirmed = "NOT_CONFIRMED";
    internal const string NoAnswer = "NO_ANSWER";

    public static readonly StageReaderResult Unanswered = Result(NoAnswer);

    public static IReadOnlyList<SecondLookRequest?> Plan(PersonNews news) =>
        Plan(news, [.. news.Texts.Select(text => LegalStageReading.FromNews(text, news.Names).Stage)]);

    public static IReadOnlyList<SecondLookRequest?> Plan(PersonNews news, IReadOnlyList<LegalStage> rules)
    {
        var forms = news.Names.Where(n => n.Any(c => !TextCharacters.IsWhiteSpaceOrInformationSeparator(c))).ToArray();
        var items = rules.Select((stage, i) => (Rules: stage, Classifier: Answer(news.Answers[i], StageReaderNames.Classifier),
            LanguageModel: Answer(news.Answers[i], StageReaderNames.LanguageModel))).ToArray();
        var votes = items.Select(i => StageVote.Decide(new(i.Rules, null), [i.Classifier, i.LanguageModel]));
        if (forms.Length == 0 || forms.Any(n => n.Any(TextCharacters.IsLineBreak)) || votes.Any(v => v.Missing || v.Stage != LegalStage.Unknown))
            return new SecondLookRequest?[items.Length];
        return [.. items.Select((x, i) => x.Classifier is { } proposed && x.LanguageModel == proposed && x.Rules != proposed && SecondLookGlossary.Fact(proposed) is not null
            ? new SecondLookRequest(news.Texts[i], forms, proposed, x.Rules) : null)];
    }

    private static LegalStage? Answer(IReadOnlyList<StageReaderResult> answers, string reader) => answers.FirstOrDefault(a => a.Reader == reader)?.Stage;

    internal static StageVoteResult Revisited(StageVoteResult vote, StageReaderResult result) => vote with
    {
        Reading = result.Stage is { } stage ? new(stage, StageBasis.SecondLookConfirmed) : vote.Reading,
        NoAnswer = vote.NoAnswer || result.Outcome == NoAnswer,
        Readers = [.. vote.Readers, result],
    };

    public static async Task<StageReaderResult> ReadAsync(SecondLookRequest request, Func<IReadOnlyList<string>, IReadOnlyList<float[]>> embed,
        Func<SecondLookQuestion, Task<SecondLookReply?>> ask)
    {
        var passages = new SecondLookPassages(request.Text, request.Names, embed);
        return await new SecondLookFacts(passages, ask).ProposedFactQuote(request).ConfigureAwait(false) is { } quote
            ? await new SecondLookVerification(passages, ask).Verify(request, quote).ConfigureAwait(false)
            : Result(NotConfirmed);
    }

    internal static StageReaderResult Result(string outcome) => new(StageReaderNames.SecondLook, null, Pattern: Pattern, Outcome: outcome);
}
