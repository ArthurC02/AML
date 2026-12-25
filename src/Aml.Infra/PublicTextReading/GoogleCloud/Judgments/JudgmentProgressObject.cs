using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Pages;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Judgments;

/// <summary>How far the collection of judgments has come, one object of the pages' bucket (cloud-platform.md#collection),
/// changed only under its generation: of two runs at once, one stops.</summary>
public sealed class JudgmentProgressObject(GoogleApi api, CloudPageSettings settings) : IJudgmentProgress, IJudgmentCoverage
{
    private const string Name = "judgments/progress.json";

    private readonly ObjectBucket bucket = new(api, settings.Bucket);

    public async Task<JudgmentCoverage?> GetAsync(CancellationToken ct) => (await ReadAsync(ct).ConfigureAwait(false)).Progress?.Covered;

    public async Task<(JudgmentProgress? Progress, long Version)> ReadAsync(CancellationToken ct) =>
        await bucket.ReadAsync(Name, ct).ConfigureAwait(false) is { } stored
            ? (JsonSerializer.Deserialize<JudgmentProgress>(stored.Content, AmlJson.Options) ?? throw new InvalidDataException("The collection's progress is empty."), stored.Generation)
            : (null, 0);

    public Task<long?> WriteAsync(JudgmentProgress progress, long over, CancellationToken ct) =>
        bucket.WriteAsync(Name, JsonSerializer.SerializeToUtf8Bytes(progress, AmlJson.Options), over, ct);
}
