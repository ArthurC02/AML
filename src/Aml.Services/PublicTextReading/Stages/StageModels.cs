using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Aml.Services.Ports;

namespace Aml.Services.PublicTextReading.Stages;

public sealed class StageModels(IEnumerable<IStageReader> readers, TimeProvider clock, StageNoAnswerObserver? noAnswer = null)
{
    internal IReadOnlyList<Task<PersonNews>> Answer(IReadOnlyList<PersonNews> news, CancellationToken ct)
    {
        var models = readers.Select(r => new StageModelCalls(r, new(r.Limits, clock, noAnswer, ct), new(1), ct)).ToArray();
        var read = models.Select(model => news.Select(person => person.Texts.Select(text => model.ReadAsync(text, person.Names)).ToArray()).ToArray()).ToArray();
        return [.. news.Select((person, p) => AnsweredAsync(person, models, [.. read.Select(ofModel => ofModel[p])]))];
    }

    private static async Task<PersonNews> AnsweredAsync(PersonNews person, StageModelCalls[] models, Task<StageReaderResult>[][] read)
    {
        var ofModels = await Task.WhenAll(read.Select(Task.WhenAll)).ConfigureAwait(false);
        List<StageReaderResult>[] answers = [.. person.Texts.Select((_, t) => ofModels.Select(ofTexts => ofTexts[t]).ToList())];
        var answered = person with { Answers = answers };
        foreach (var model in models.Where(m => m.LooksAgain)) await LookAgainAsync(model, answered, answers).ConfigureAwait(false);
        return answered;
    }

    private static async Task LookAgainAsync(StageModelCalls model, PersonNews person, List<StageReaderResult>[] answers)
    {
        foreach (var (request, own) in SecondLook.Plan(person).Zip(answers).Where(x => x.First is not null))
            own.Add(await model.LookAgainAsync(request!).ConfigureAwait(false));
    }
}
