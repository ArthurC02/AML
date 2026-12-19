using System.Security.Cryptography;
using System.Text;
using Aml.Infra.PublicTextReading.Onnx;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;
using Aml.Hosting.PublicTextReading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Integration.PublicTextReading;

/// <summary>The paired evidence's directory, manifest, addition weights and earlier-context input, on tiny made-up files
/// (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
[Integration(typeof(EventEvidenceDirectory), typeof(EarlierContextInput), typeof(AdditionNetwork), typeof(OnnxNewsModel), typeof(NewsModelConfiguration))]
public sealed class EventEvidenceFilesTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"aml-evidence-{Guid.NewGuid():N}");
    private string Evidence => Path.Combine(root, "evidence");
    private string Pair => Path.Combine(root, "pair");
    private readonly BertWordPiece tokenizer;

    public EventEvidenceFilesTests()
    {
        Directory.CreateDirectory(Evidence);
        Directory.CreateDirectory(Path.Combine(Pair, "ner"));
        Directory.CreateDirectory(Path.Combine(Pair, "ev"));
        var vocab = Path.Combine(root, "vocab.txt");
        File.WriteAllLines(vocab, ["[PAD]", "[unused1]", "[unused2]", "[UNK]", "[CLS]", "[SEP]", "王", "大", "明", "遭", "起", "訴", "。", "案"]);
        tokenizer = new BertWordPiece(vocab);
    }

    public void Dispose() => Directory.Delete(root, true);

    private static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static readonly (string Ner, string Event) PairHashes = (Sha("ner"), Sha("ev"));

    private string WriteBundle(Func<string, string>? hashOf = null)
    {
        foreach (var name in EventEvidenceDirectory.Files) File.WriteAllText(Path.Combine(Evidence, name), name);
        hashOf ??= Sha;
        var files = string.Join(',', EventEvidenceDirectory.Files.Select(n => $"\"{n}\":\"{hashOf(n)}\""));
        var manifest = $"{{\"files\":{{{files}}},\"pair\":{{\"ner\":\"{Sha("ner")}\",\"ev\":\"{Sha("ev")}\"}}}}";
        File.WriteAllText(Path.Combine(Evidence, "evidence.json"), manifest);
        return manifest;
    }

    [Fact]
    public void A_bundle_its_manifest_names_is_read_and_named_by_the_manifests_digest()
    {
        var manifest = WriteBundle();

        Assert.Equal(Sha(manifest)[..12], EventEvidenceDirectory.Check(Evidence, PairHashes));
    }

    [Fact]
    public void A_missing_file_is_refused_by_name()
    {
        WriteBundle();
        File.Delete(Path.Combine(Evidence, "owner.onnx"));

        Assert.Equal("owner.onnx is missing", Assert.Throws<InvalidDataException>(() => EventEvidenceDirectory.Check(Evidence, PairHashes)).Message);
    }

    [Fact]
    public void A_file_of_another_hash_is_refused_by_name()
    {
        WriteBundle(n => n == "subject-reader.onnx" ? Sha("other") : Sha(n));

        Assert.StartsWith("subject-reader.onnx has SHA-256 ", Assert.Throws<InvalidDataException>(() => EventEvidenceDirectory.Check(Evidence, PairHashes)).Message);
    }

    [Fact]
    public void A_pair_other_than_the_one_the_bundle_was_built_for_is_refused()
    {
        WriteBundle();

        Assert.StartsWith("ner/model.onnx has SHA-256 ", Assert.Throws<InvalidDataException>(() => EventEvidenceDirectory.Check(Evidence, (Sha("another ner"), Sha("ev")))).Message);
        Assert.StartsWith("ev/model.onnx has SHA-256 ", Assert.Throws<InvalidDataException>(() => EventEvidenceDirectory.Check(Evidence, (Sha("ner"), Sha("another ev")))).Message);
    }

    [Theory]
    [InlineData("{\"aml_event_caption_version\":1}")]
    [InlineData("{\"aml_event_document_context\":true}")]
    public void Paired_evidence_beside_an_event_model_that_reads_more_than_the_sentence_is_refused_before_any_model_opens(string eventConfig)
    {
        File.WriteAllText(Path.Combine(Pair, "ev", "config.json"), eventConfig);

        Assert.Equal("Paired evidence needs an event model that reads sentences alone",
            Assert.Throws<InvalidDataException>(() => new OnnxNewsModel(Pair, Evidence)).Message);
        var settings = new Dictionary<string, string?> { ["NewsModels:Directory"] = Pair, ["NewsModels:EvidenceDirectory"] = Evidence };
        Assert.Equal("NewsModels:EvidenceDirectory beside NewsModels:Directory: Paired evidence needs an event model that reads sentences alone; unset the one or point the other at a model that fits.",
            Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddNewsModel(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())).Message);
    }

    [Fact]
    public void A_bundle_without_a_manifest_is_refused()
    {
        Assert.Equal("The event evidence directory has no evidence.json", Assert.Throws<InvalidDataException>(() => EventEvidenceDirectory.Check(Evidence, PairHashes)).Message);
    }

    private static string Net(float output) => $"[[{string.Join(',', Enumerable.Repeat("0", 1200))}],[{string.Join(',', Enumerable.Repeat("0", 24))}],[{string.Join(',', Enumerable.Repeat("0", 24))}],[{output}]]";

    [Fact]
    public void The_addition_weights_and_bar_are_read_from_their_file()
    {
        var path = Path.Combine(Evidence, "addition.json");
        File.WriteAllText(path, $"{{\"nets\":[{Net(0)},{Net(0)}],\"add\":0.625}}");

        var network = AdditionNetwork.Read(path);

        Assert.Equal((.625f, .5f), (network.Bar, network.Score(new float[50])));
    }

    [Fact]
    public void A_bar_that_overflows_to_infinity_is_refused()
    {
        var path = Path.Combine(Evidence, "addition.json");
        File.WriteAllText(path, $"{{\"nets\":[{Net(0)},{Net(0)}],\"add\":1e999}}");

        var refusal = Assert.Throws<InvalidDataException>(() => AdditionNetwork.Read(path));

        Assert.Equal("addition.json is not an addition scorer: The addition scorer's bar is not finite", refusal.Message);
    }

    [Theory]
    [InlineData("{\"nets\":[]}")]
    [InlineData("{\"nets\":[],\"add\":\"high\"}")]
    [InlineData("{\"nets\":{},\"add\":0.5}")]
    [InlineData("{\"nets\":[null],\"add\":0.5}")]
    [InlineData("[1]")]
    [InlineData("not json")]
    public void A_malformed_addition_file_is_refused_by_name(string content)
    {
        var path = Path.Combine(Evidence, "addition.json");
        File.WriteAllText(path, content);

        Assert.StartsWith("addition.json is not an addition scorer: ", Assert.Throws<InvalidDataException>(() => AdditionNetwork.Read(path)).Message);
    }

    [Theory]
    [InlineData("not json", "evidence.json is not JSON: ")]
    [InlineData("[]", "evidence.json is not a JSON object")]
    [InlineData("{\"files\":[],\"pair\":{}}", "evidence.json gives no SHA-256 for files.embedding.onnx")]
    [InlineData("{\"files\":{\"embedding.onnx\":1}}", "evidence.json gives no SHA-256 for files.embedding.onnx")]
    public void A_malformed_manifest_is_refused_by_name(string content, string message)
    {
        WriteBundle();
        File.WriteAllText(Path.Combine(Evidence, "evidence.json"), content);

        Assert.StartsWith(message, Assert.Throws<InvalidDataException>(() => EventEvidenceDirectory.Check(Evidence, PairHashes)).Message);
    }

    // [PAD]0 [unused1]1 [unused2]2 [UNK]3 [CLS]4 [SEP]5 王6 大7 明8 遭9 起10 訴11 。12 案13
    [Fact]
    public void The_earlier_words_go_between_the_form_and_the_sentence_with_a_separator_after_them()
    {
        var input = EarlierContextInput.Assemble(tokenizer, "王大明", "案起訴。", "王大明遭起訴。");

        Assert.Equal([4, 6, 7, 8, 5, 1, 6, 7, 8, 2, 9, 10, 11, 12, 5, 13, 10, 11, 12, 5], input!.Value.Ids);
        Assert.Equal(15, input.Value.Segment);
    }

    [Fact]
    public void A_cropped_earlier_text_ends_before_a_form_whose_closing_marker_was_cut()
    {
        // A question of 280 tokens leaves 39 for the earlier text: 王大明, 33 × 案 and the open marker of the second 王大明.
        var input = EarlierContextInput.Assemble(tokenizer, "王大明", new string('案', 274), "王大明" + new string('案', 33) + "王大明");

        Assert.Equal([1, 6, 7, 8, 2, .. Enumerable.Repeat(13, 33)], input!.Value.Ids[5..43]);
        Assert.Equal(5 + 38 + 1, input.Value.Segment);
        Assert.Equal(5 + 38 + 1 + 275, input.Value.Ids.Length);
    }

    [Theory]
    [InlineData(275, "王大明遭起訴。", false)]
    [InlineData(274, "", false)]
    [InlineData(274, "王大明遭起訴。", true)]
    public void A_question_over_280_tokens_or_no_earlier_words_gives_no_input(int sentence, string earlier, bool given) =>
        Assert.Equal(given, EarlierContextInput.Assemble(tokenizer, "王大明", new string('案', sentence), earlier) is not null);
}
