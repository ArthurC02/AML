namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

/// <summary>Unit-normalised vectors, in input order, using the measured stage retrieval encoder.</summary>
public interface IStageEmbedding
{
    IReadOnlyList<float[]> Embed(IReadOnlyList<string> inputs, CancellationToken ct);
}
