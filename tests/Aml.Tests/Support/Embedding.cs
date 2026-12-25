using Aml.Core.PublicTextReading.Stages.SecondLooks;

namespace Aml.Tests;

internal sealed class Embedding(Func<string, float> value) : IStageEmbedding
{
    public IReadOnlyList<float[]> Embed(IReadOnlyList<string> inputs, CancellationToken ct) => [.. inputs.Select(s => new[] { value(s) })];
}
