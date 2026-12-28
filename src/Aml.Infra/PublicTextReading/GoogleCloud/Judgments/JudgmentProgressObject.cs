using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Judgments;

public sealed class JudgmentProgressObject(GoogleApi api, CloudDocumentSettings settings) : IJudgmentProgress, IJudgmentCoverage
{
    private const string Name = "judgments/progress.json";

    private readonly ObjectBucket bucket = new(api, settings.Bucket);

    public async Task<JudgmentCoverage?> GetAsync(CancellationToken ct) => (await ReadAsync(ct).ConfigureAwait(false)).Progress?.Covered;

    public async Task<(JudgmentProgress? Progress, long Version)> ReadAsync(CancellationToken ct) =>
        await bucket.ReadAsync(Name, ct).ConfigureAwait(false) is { } stored
            ? (JsonSerializer.Deserialize<JudgmentProgress>(stored.Content, AmlJson.Options) ?? throw new InvalidDataException("The collection's progress is empty."), stored.Generation)
            : (null, 0);

    public Task<long?> WriteAsync(JudgmentProgress progress, long over, CancellationToken ct) =>
        bucket.WriteAsync(new(Name, JsonSerializer.SerializeToUtf8Bytes(progress, AmlJson.Options)), over, ct);
}
