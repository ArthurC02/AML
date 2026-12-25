namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

public interface IStageEmbedding
{
    IReadOnlyList<float[]> Embed(IReadOnlyList<string> inputs, CancellationToken ct);
}
