using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;

namespace Aml.Tests.Integration.PublicTextReading;

/// <summary>Holds the pair with its evidence models once for the parity tests, loaded on first use.</summary>
public sealed class EventEvidenceBundle : IDisposable
{
    internal static readonly (string? Pair, string? Evidence, string? Parity) Settings = (Environment.GetEnvironmentVariable("AML_NEWS_MODELS"),
        Environment.GetEnvironmentVariable("AML_EVENT_EVIDENCE"), Environment.GetEnvironmentVariable("AML_EVENT_EVIDENCE_PARITY"));

    private readonly Lazy<OnnxNewsModel> model = new(() => new OnnxNewsModel(Settings.Pair!, Settings.Evidence!));

    internal OnnxNewsModel Model => model.Value;

    internal OnnxEventEvidence Evidence => (OnnxEventEvidence)Model.EventEvidence!;

    public void Dispose()
    {
        if (model.IsValueCreated) model.Value.Dispose();
    }
}

/// <summary>
/// The evidence models in .NET give what they gave where they were exported (watchlist-and-adverse-information.md#paired-evidence-opt-in).
/// Set AML_NEWS_MODELS to the pair, AML_EVENT_EVIDENCE to the evidence directory and AML_EVENT_EVIDENCE_PARITY to the folder of
/// parity files: participants.bin, owner.bin, addition.bin, subject-reader.bin/.jsonl, cast-reader.bin/.jsonl,
/// earlier-context.bin/.jsonl; skipped without them.
/// </summary>
[Integration(typeof(OnnxEventEvidence), typeof(OnnxNewsModel))]
public sealed class OnnxEventEvidenceParityTests(EventEvidenceBundle bundle) : IClassFixture<EventEvidenceBundle>
{
    // Largest difference allowed: a participant or owner score; an addition score; a reader's logit; an earlier-context probability.
    private const float ScoreTolerance = 2e-5f, AdditionTolerance = 1e-4f, LogitTolerance = .003f, EarlierContextTolerance = .05f;

    // Earlier-context probabilities allowed on the other side of the 0.40 cut from where they were exported.
    private const int EarlierContextSideChanges = 2;

    private static void RequireModels()
    {
        var (pair, evidence, _) = EventEvidenceBundle.Settings;
        Assert.SkipWhen(string.IsNullOrEmpty(pair) || string.IsNullOrEmpty(evidence),
            "AML_NEWS_MODELS or AML_EVENT_EVIDENCE is not set: the models are outside the repository");
    }

    private static string File(string name)
    {
        RequireModels();
        var parity = EventEvidenceBundle.Settings.Parity;
        Assert.SkipWhen(string.IsNullOrEmpty(parity), "AML_EVENT_EVIDENCE_PARITY is not set: the parity files are outside the repository");
        return Path.Combine(parity!, name);
    }

    private static float[] Floats(BinaryReader reader, int count)
    {
        var values = new float[count];
        reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(values.AsSpan()));
        return values;
    }

    private static int Sides(IEnumerable<(float Actual, float Expected)> pairs, params double[] bars) =>
        pairs.Sum(p => bars.Count(bar => p.Actual >= bar != p.Expected >= bar));

    private static float Largest(IEnumerable<(float Actual, float Expected)> pairs) => pairs.Select(p => Math.Abs(p.Actual - p.Expected)).DefaultIfEmpty().Max();

    private static void Report(string what, int rows, float largest, int sides) =>
        TestContext.Current.TestOutputHelper?.WriteLine($"{what}: rows={rows} largest={largest:G6} sideChanges={sides}");

    [Fact]
    public void The_participant_model_gives_its_exported_scores()
    {
        using var reader = new BinaryReader(System.IO.File.OpenRead(File("participants.bin")));
        List<(float, float)> person = [], none = [];
        var rows = 0;
        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            int n = reader.ReadInt32(), p = reader.ReadInt32();
            var (personScores, noneScores) = bundle.Evidence.Participants(Floats(reader, n * p * OnnxEventEvidence.ParticipantWidth), n, p);
            person.AddRange(personScores.Zip(Floats(reader, n * p)));
            none.AddRange(noneScores.Zip(Floats(reader, n)));
            rows += n;
        }

        var (largest, sides) = (Math.Max(Largest(person), Largest(none)), Sides(person, .40) + Sides(none, .50));
        Report("participants", rows, largest, sides);
        Assert.True(rows > 0 && largest < ScoreTolerance && sides == 0);
    }

    [Fact]
    public void The_owner_model_gives_the_mean_of_its_exported_components()
    {
        var data = System.IO.File.ReadAllBytes(File("owner.bin"));
        var values = MemoryMarshal.Cast<byte, float>(data).ToArray();
        var rows = values.Chunk(OnnxEventEvidence.OwnerWidth + 2).ToArray();

        var probability = bundle.Evidence.Owner([.. rows.SelectMany(r => r[..OnnxEventEvidence.OwnerWidth])], rows.Length);

        List<(float, float)> pairs = [.. probability.Zip(rows.Select(r => (r[^2] + r[^1]) / 2))];
        var (largest, sides) = (Largest(pairs), Sides(pairs, .15, .40, .70));
        Report("owner", rows.Length, largest, sides);
        Assert.True(rows.Length > 0 && largest <= ScoreTolerance && sides == 0);
    }

    [Fact]
    public void The_addition_scorer_gives_its_exported_scores()
    {
        var values = MemoryMarshal.Cast<byte, float>(System.IO.File.ReadAllBytes(File("addition.bin"))).ToArray();
        var rows = values.Chunk(51).ToArray();

        List<(float, float)> pairs = [.. rows.Select(r => (bundle.Evidence.Addition(r[..50]), r[50]))];
        var (largest, sides) = (Largest(pairs), Sides(pairs, .40, bundle.Evidence.AdditionBar));
        Report("addition", rows.Length, largest, sides);
        Assert.True(rows.Length > 0 && largest <= AdditionTolerance && sides == 0);
    }

    private static List<(int[] Ids, int Segment)> Inputs(string name, Func<JsonNode, JsonNode> input) =>
        [.. System.IO.File.ReadLines(File(name)).Select(l => input(JsonNode.Parse(l)!)).Select(n => (n["Ids"]!.AsArray().Select(v => (int)v!).ToArray(), (int)n["Seg"]!))];

    [Theory]
    [InlineData("subject-reader")]
    [InlineData("cast-reader")]
    public void Each_reader_gives_its_exported_logits(string name)
    {
        var inputs = Inputs(name + ".jsonl", n => n);
        var expected = MemoryMarshal.Cast<byte, float>(System.IO.File.ReadAllBytes(File(name + ".bin"))).ToArray();
        Func<int[], int, float[]> read = name == "subject-reader" ? bundle.Evidence.SubjectReader : bundle.Evidence.CastReader;

        List<(float, float)> pairs = [.. inputs.SelectMany(i => read(i.Ids, i.Segment)).Zip(expected)];
        static float Sigmoid(float z) => 1 / (1 + MathF.Exp(-z));
        var (largest, sides) = (Largest(pairs), Sides(pairs.Select(p => (Sigmoid(p.Item1), Sigmoid(p.Item2))), .40));
        Report(name, inputs.Count, largest, sides);
        Assert.Equal(inputs.Count * OnnxEventEvidence.Logits, expected.Length);
        Assert.True(inputs.Count > 0 && largest <= LogitTolerance && sides == 0);
    }

    [Fact]
    public void The_earlier_context_reader_gives_its_exported_probabilities()
    {
        var inputs = Inputs("earlier-context.jsonl", n => n["Input"]!);
        var expected = MemoryMarshal.Cast<byte, float>(System.IO.File.ReadAllBytes(File("earlier-context.bin"))).ToArray();

        List<(float, float)> pairs = [.. inputs.SelectMany(i => bundle.Evidence.EarlierContext(i.Ids, i.Segment)).Zip(expected)];
        var (largest, sides) = (Largest(pairs), Sides(pairs, .40));
        Report("earlier-context", inputs.Count, largest, sides);
        Assert.Equal(inputs.Count * OnnxEventEvidence.Probabilities, expected.Length);
        Assert.True(inputs.Count > 0 && largest <= EarlierContextTolerance && sides <= EarlierContextSideChanges);
    }

    [Fact]
    public void A_text_gives_one_vector_of_768_a_token_and_the_version_names_the_bundle()
    {
        RequireModels();
        var vectors = bundle.Evidence.Vectors("臺北地檢署今日依詐欺罪嫌起訴張文華。");

        Assert.Equal(vectors.Tokens.Count * TokenVectors.Width, vectors.Values.Length);
        Assert.Contains($" evidence:{bundle.Evidence.Version}", bundle.Model.Version, StringComparison.Ordinal);
    }
}
