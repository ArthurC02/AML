using System.Text.Json;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Aml.Infra.PublicTextReading.Llm;
using Aml.Infra.PublicTextReading.Onnx.StageModels;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(OnnxStageEmbedding), typeof(LlmSecondLookReader))]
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

    [Fact]
    public async Task The_live_second_look_matches_the_measured_proposals_and_standing_stages()
    {
        var (model, rows) = (EmbeddingDirectory, Environment.GetEnvironmentVariable("AML_SECOND_LOOK_PARITY_ROWS"));
        var (url, tag) = (Environment.GetEnvironmentVariable("StageModels__LlmUrl"), Environment.GetEnvironmentVariable("StageModels__LlmModel"));
        Assert.SkipWhen(string.IsNullOrEmpty(model) || string.IsNullOrEmpty(rows) || string.IsNullOrEmpty(url) || string.IsNullOrEmpty(tag),
            "The embedding, in-bank LLM or AML_SECOND_LOOK_PARITY_ROWS is not configured.");
        using var embedding = new OnnxStageEmbedding(model!);
        using var http = new HttpClient { BaseAddress = new Uri(url!), Timeout = TimeSpan.FromSeconds(300) };
        var reader = new LlmSecondLookReader(new LlmChat(http, tag!));
        var looks = new List<Look>();
        foreach (var line in File.ReadLines(rows!))
            looks.Add(await LookAsync(line, embedding, q => reader.ReadAsync(q, http.Timeout, TestContext.Current.CancellationToken)));

        var (asked, noAnswer, different) = (looks.Count(l => l.Asked), looks.Count(l => l.NoAnswer), looks.Count(l => l.ProposalDiffers || l.StandingDiffers));
        var missing = looks.Where(l => l.Missing is not null).GroupBy(l => l.Missing!).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}: {g.Count()}").ToList();
        var types = missing.Count == 0 ? "none" : string.Join(", ", missing);
        var counts = $"{looks.Count} rows, {asked} eligible, {different} differing, {noAnswer} missing answers. "
            + $"Proposal differences: {looks.Count(l => l.ProposalDiffers)}; standing differences: {looks.Count(l => l.StandingDiffers)}; missing answer types: {types}.";
        TestContext.Current.SendDiagnosticMessage(counts);
        Assert.True(asked > 0 && noAnswer == 0 && different * 100L <= looks.Count * 2L, counts);
    }

    private sealed record Look(bool Asked, bool ProposalDiffers, bool StandingDiffers, bool NoAnswer, string? Missing);

    private static async Task<Look> LookAsync(string line, OnnxStageEmbedding embedding, Func<SecondLookQuestion, Task<SecondLookReply?>> read)
    {
        var ct = TestContext.Current.CancellationToken;
        ct.ThrowIfCancellationRequested();
        using var json = JsonDocument.Parse(line);
        var row = json.RootElement;
        var text = row.GetProperty("text").GetString()!;
        var names = row.GetProperty("names").EnumerateArray().Select(n => n.GetString()!).ToArray();
        var rules = Stage(row, "rules") ?? throw new InvalidDataException("A parity row has no rules stage.");
        var news = new PersonNews([text], names) { Answers = [[new(StageReaderNames.Classifier, Stage(row, "classifier")), new(StageReaderNames.LanguageModel, Stage(row, "llm"))]] };
        var request = Assert.Single(SecondLook.Plan(news, [rules]));
        LegalStage? proposal = null;
        StageReaderResult? entry = null;
        var failure = request is null ? null : await Record.ExceptionAsync(async () => entry = await SecondLook.ReadAsync(request, inputs => embedding.Embed(inputs, ct), q =>
        {
            if (q.Verify) proposal = request.Proposed;
            return read(q);
        }));
        return new(request is not null, proposal != Stage(row, "proposed"), entry?.Stage != Stage(row, "standing"), failure is not null, failure?.GetType().Name);
    }

    private static LegalStage? Stage(JsonElement row, string property)
    {
        if (row.GetProperty(property).GetString() is not { } stage) return null;
        return Enum.TryParse<LegalStage>(stage, true, out var value) && Enum.IsDefined(value) ? value : throw new InvalidDataException("Invalid stage in a parity row.");
    }
}
