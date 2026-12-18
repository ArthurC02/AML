using Aml.Core.PublicTextReading.Stages.SecondLooks;

namespace Aml.Tests;

/// <summary>A second-look embedding that gives each input the one value a test computes from it.</summary>
internal sealed class Embedding(Func<string, float> value) : IStageEmbedding
{
    public IReadOnlyList<float[]> Embed(IReadOnlyList<string> inputs, CancellationToken ct) => [.. inputs.Select(s => new[] { value(s) })];
}
