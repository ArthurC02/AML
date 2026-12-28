using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Aml.Services.Ports;

namespace Aml.Services.PublicTextReading.Stages;

internal sealed class StageModelCalls(IStageReader model, BudgetedCalls calls, CancellationToken ct)
{
    public bool LooksAgain => model.SecondLook is not null;

    public async Task<StageReaderResult> ReadAsync(string text, IReadOnlyList<string> names) =>
        StageReaderResult.Of(model.Name, await calls.AnswerAsync(model.Name, limit => model.ReadAsync(text, names, limit, ct)).ConfigureAwait(false), text);

    public async Task<StageReaderResult> LookAgainAsync(SecondLookRequest request)
    {
        var (embedding, readAsync) = model.SecondLook!;
        var (result, _) = await calls.TryAsync(StageReaderNames.SecondLook, () => SecondLook.ReadAsync(request, Embed, Ask)).ConfigureAwait(false);
        return result ?? SecondLook.Unanswered;

        IReadOnlyList<float[]> Embed(IReadOnlyList<string> inputs)
        {
            _ = calls.NextLimit();
            return embedding.Embed(inputs, ct);
        }

        Task<SecondLookReply?> Ask(SecondLookQuestion question) => calls.SpendAsync(limit => readAsync(question, limit, ct));
    }
}
