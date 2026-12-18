using System.Text.Json;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Aml.Infra.PublicTextReading.Ollama;
using Aml.Infra.PublicTextReading.Onnx.StageModels;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(OnnxStageEmbedding), typeof(OllamaSecondLookReader))]
public sealed class SecondLookParityTests
{
    private static string? EmbeddingDirectory =>
        Environment.GetEnvironmentVariable("StageModels__EmbeddingDirectory") ?? Environment.GetEnvironmentVariable("AML_EMBEDDING_DIRECTORY");

    [Fact]
    public void The_measured_embedding_has_identical_tokens_and_equivalent_floats()
    {
        var (model, rows) = (EmbeddingDirectory, Environment.GetEnvironmentVariable("AML_SECOND_LOOK_EMBED_PARITY"));
        Assert.SkipWhen(string.IsNullOrEmpty(model) || string.IsNullOrEmpty(rows), "The embedding model or AML_SECOND_LOOK_EMBED_PARITY is not configured.");
        using var embedding = new OnnxStageEmbedding(model!);
        var examples = File.ReadLines(rows!).Select(line =>
        {
            using var json = JsonDocument.Parse(line);
            var row = json.RootElement;
            return (Text: row.GetProperty("text").GetString()!, Tokens: row.GetProperty("ids").EnumerateArray().Select(i => i.GetInt64()).ToArray(),
                First8: row.GetProperty("first8").EnumerateArray().Select(i => i.GetSingle()).ToArray());
        }).ToArray();
        Assert.NotEmpty(examples);
        var vectors = embedding.Embed(examples.Select(e => e.Text).ToArray(), TestContext.Current.CancellationToken);
        var tokenDiffs = examples.Count(e => !embedding.TokenIds(e.Text).SequenceEqual(e.Tokens));
        var vectorDiffs = examples.Zip(vectors).Count(p => p.First.First8.Length != 8
            || p.First.First8.Zip(p.Second).Any(x => Math.Abs(x.First - x.Second) > 1e-4));

        Assert.True(tokenDiffs == 0 && vectorDiffs == 0, $"{examples.Length} rows, {tokenDiffs} token differences and {vectorDiffs} vector differences.");
    }

    // Reviewers point this at development rows only: text, names, rules, classifier, llm, proposed, standing.
    [Fact]
    public async Task The_live_second_look_matches_the_measured_proposals_and_standing_stages()
    {
        var (model, rows) = (EmbeddingDirectory, Environment.GetEnvironmentVariable("AML_SECOND_LOOK_PARITY_ROWS"));
        var (url, tag) = (Environment.GetEnvironmentVariable("StageModels__LlmUrl"), Environment.GetEnvironmentVariable("StageModels__LlmModel"));
        Assert.SkipWhen(string.IsNullOrEmpty(model) || string.IsNullOrEmpty(rows) || string.IsNullOrEmpty(url) || string.IsNullOrEmpty(tag),
            "The embedding, in-bank LLM or AML_SECOND_LOOK_PARITY_ROWS is not configured.");
        using var embedding = new OnnxStageEmbedding(model!);
        using var http = new HttpClient { BaseAddress = new Uri(url!), Timeout = TimeSpan.FromSeconds(300) };
        var ct = TestContext.Current.CancellationToken;
        var reader = new OllamaSecondLookReader(http, tag!);
        var total = 0;
        var asked = 0;
        var different = 0;
        var differentProposals = 0;
        var differentStanding = 0;
        var noAnswer = 0;
        var missingByType = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(rows!))
        {
            ct.ThrowIfCancellationRequested();
            using var json = JsonDocument.Parse(line);
            var row = json.RootElement;
            var text = row.GetProperty("text").GetString()!;
            var names = row.GetProperty("names").EnumerateArray().Select(n => n.GetString()!).ToArray();
            var rules = Stage(row, "rules") ?? throw new InvalidDataException("A parity row has no rules stage.");
            var request = Assert.Single(SecondLook.Plan([new(text, rules, Stage(row, "classifier"), Stage(row, "llm"))], names));
            if (request is not null) asked++;
            var (proposal, entry) = request is null ? default
                : await SecondLook.ReadAsync(request, embedding, (q, token) => reader.ReadAsync(q, http.Timeout, token), ct, e =>
                {
                    var type = e.GetType().Name;
                    missingByType[type] = missingByType.GetValueOrDefault(type) + 1;
                });
            var proposalDiffers = proposal != Stage(row, "proposed");
            var standingDiffers = entry?.Stage != Stage(row, "standing");
            if (proposalDiffers) differentProposals++;
            if (standingDiffers) differentStanding++;
            if (proposalDiffers || standingDiffers) different++;
            if (entry?.Outcome == SecondLook.NoAnswer) noAnswer++;
            total++;
        }

        var types = missingByType.Count == 0 ? "none" : string.Join(", ", missingByType.Select(pair => $"{pair.Key}: {pair.Value}"));
        var counts = $"{total} rows, {asked} eligible, {different} differing, {noAnswer} missing answers. "
            + $"Proposal differences: {differentProposals}; standing differences: {differentStanding}; missing answer types: {types}.";
        TestContext.Current.SendDiagnosticMessage(counts);
        Assert.True(asked > 0 && noAnswer == 0 && different * 100L <= total * 2L, counts);
    }

    private static LegalStage? Stage(JsonElement row, string property) =>
        row.GetProperty(property).GetString() is { } stage && Enum.TryParse<LegalStage>(stage, true, out var value) && Enum.IsDefined(value)
            ? value
            : row.GetProperty(property).ValueKind == JsonValueKind.Null ? null : throw new InvalidDataException("Invalid stage in a parity row.");
}
