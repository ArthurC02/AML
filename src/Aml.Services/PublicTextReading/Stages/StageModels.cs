using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Aml.Services.Ports;

namespace Aml.Services.PublicTextReading.Stages;

public sealed class StageModels(IEnumerable<IStageReader> readers, TimeProvider clock, StageNoAnswerObserver? noAnswer = null)
{
    internal async Task<IReadOnlyList<PersonNews>> AnswerAsync(IReadOnlyList<PersonNews> news, CancellationToken ct)
    {
        var answers = news.Select(person => person.Texts.Select(_ => new List<StageReaderResult>()).ToArray()).ToArray();
        var texts = news.SelectMany((person, p) => person.Texts.Select((text, t) => (Text: text, person.Names, Answers: answers[p][t]))).ToArray();
        var models = readers.Select(r => new StageModelCalls(r, new(r.Limits, clock, noAnswer, ct), ct)).ToArray();
        var read = models.SelectMany(_ => texts, (model, asked) => (asked.Answers, Answer: model.ReadAsync(asked.Text, asked.Names))).ToArray();
        foreach (var (own, result) in read.Zip(await Task.WhenAll(read.Select(r => r.Answer)).ConfigureAwait(false))) own.Answers.Add(result);
        foreach (var (model, p) in models.Where(m => m.LooksAgain).SelectMany(_ => Enumerable.Range(0, news.Count), (model, p) => (model, p)))
            await LookAgainAsync(model, news[p] with { Answers = answers[p] }, answers[p]).ConfigureAwait(false);
        return [.. news.Select((person, p) => person with { Answers = answers[p] })];
    }

    private static async Task LookAgainAsync(StageModelCalls model, PersonNews person, List<StageReaderResult>[] answers)
    {
        foreach (var (request, own) in SecondLook.Plan(person).Zip(answers).Where(x => x.First is not null))
            own.Add(await model.LookAgainAsync(request!).ConfigureAwait(false));
    }
}
