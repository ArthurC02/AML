using System.Security.Cryptography;
using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Infra.PublicTextReading.Onnx;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;

internal static partial class NewsGate
{
    private sealed record Split(string Name, string Folder, string Stem, string Cache, string[] Sources,
        string CorpusHash, string LabelHash, string TagHash, string EventHash);

    private static readonly Split Dev = new("dev", "data-r12", "dev", "cache",
        ["review-current/fix", "v7/ver", "v6/npa/fin", "v6/ver"],
        "c32c5bcc726b82cd726a32e87dfec065a46a7491a19bdf5ec776879834e2e8b3",
        "3713f21a3765e86e7f55c0e30e0fb8785aa329415704c5d434e9d6c7c549e792",
        "32d4bed61a6015dd16060a252ab2005270214c32b02190d7b25cb5c273f78940",
        "8ba71cf1ef16f9fa91b864f14026677726ab5cdd2a1259519bc357a3a730df0c");
    private static readonly Split Dev2 = new("dev2", "data-dev2", "train", "cache-dev2", ["v10/ver"],
        "2dc6122c6129e670c2e6b08d939b905dcaf8f70acbc3becc8327be76f77fc317",
        "288ebb6808afef17f4a48f56d4c2f00659b857255819515db645560bae85b5ee",
        "aa07f8d16f6da082397001f70251d18ebd18ae22efa3c8a9457141a9bd6b585e",
        "33ade5e69815060a20ce692917ef481feadc75d5ca25e539ae0024e2ff65b7d3");

    private static string Check(string path, string digest)
    {
        using var file = File.OpenRead(path);
        if (Convert.ToHexStringLower(SHA256.HashData(file)) != digest) throw new InvalidDataException();
        return path;
    }

    private static (List<Doc>, Dictionary<string, Doc>) Documents(string train, Split split)
    {
        var file = Check(Path.Combine(train, "measurements", "wi07-280", "evaluation", split.Stem + ".jsonl"), split.CorpusHash);
        var docs = File.ReadLines(file).Select(l => JsonSerializer.Deserialize<Doc>(l, Json.Options)!.ForReading()).ToList();
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(train, split.Folder, "split.json")));
        var expected = manifest.RootElement.GetProperty("dev").Deserialize<string[]>()!;
        var byName = docs.ToDictionary(d => d.Name);
        var names = byName.Keys.ToHashSet();
        if (names.Count != docs.Count || expected.Length != docs.Count || !names.SetEquals(expected))
            throw new InvalidDataException();
        return (docs, byName);
    }
    private enum Detail { Labels, Trace, Review }
    private static (List<Doc>, Dictionary<string, Reference>) LoadDevelopment(string train, string data, Split split,
        Detail detail, Action<Doc, JsonElement, Reference>? inspect = null)
    {
        var (docs, byName) = Documents(train, split);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var references = new Dictionary<string, Reference>();
        foreach (var name in byName.Keys.Order(StringComparer.Ordinal))
        {
            var path = split.Sources.Select(s => Path.Combine(data, "labels", s, name + ".json")).First(File.Exists);
            var bytes = File.ReadAllBytes(path);
            hash.AppendData(SHA256.HashData(bytes));
            using var label = JsonDocument.Parse(bytes);
            var doc = byName[name];
            var reference = new Reference(label.RootElement, detail == Detail.Labels ? null : new TriggerIndex(doc.Text), detail == Detail.Review);
            references.Add(name, reference);
            inspect?.Invoke(doc, label.RootElement, reference);
        }
        if (Convert.ToHexStringLower(hash.GetHashAndReset()) != split.LabelHash) throw new InvalidDataException();
        return (docs, references);
    }
    private static bool Same(NewsModelReadout a, NewsModelReadout b) =>
        JsonSerializer.SerializeToUtf8Bytes(a).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(b));

    private sealed class Original(INewsModel model) : INewsModel
    {
        public string Version => model.Version;
        public IReadOnlyList<TaggedSpan> Tag(string text) => model.Tag(text);
        public bool EventInputFits(string form, string sentence) => false;
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs)
            => model.Events(pairs);
    }

    internal enum Mode { Standard, Compare, Families, Live, Parity, Coverage, Trace, Evidence, Context, Scope, Local, Reuse }

    internal static void Run(Mode mode)
    {
        var train = Environment.GetEnvironmentVariable("AML_TRAIN") ?? throw new InvalidOperationException();
        var data = Environment.GetEnvironmentVariable("AML_DATA") ?? throw new InvalidOperationException();
        var pair = Path.Combine(train, "measurements", "aml43-pair");
        if (mode is Mode.Evidence or Mode.Context or Mode.Scope or Mode.Local or Mode.Reuse)
            Console.WriteLine("Historical tool-only word filter (EvidenceProbe)");
        VerifyModels(pair);
        using var model = new OnnxNewsModel(pair);
        var paired = mode is Mode.Compare or Mode.Context or Mode.Scope or Mode.Local or Mode.Reuse;
        var tokenizer = paired ? new BertWordPiece(Path.Combine(pair, "ner/vocab.txt")) : null;
        if (paired && mode != Mode.Compare) Console.WriteLine($"Historical tool-only ContextProbe mode={mode}");
        var first = new Measurement(mode, model, tokenizer).Measure(Dev, train, data, pair);
        var second = new Measurement(mode, model, tokenizer).Measure(Dev2, train, data, pair);
        Console.WriteLine($"pooled {first + second} bothPass={first.Pass && second.Pass}");
    }
    private static void VerifyModels(string pair)
    {
        Check(Path.Combine(pair, "ner/model.onnx"), "5fe102bb56cb0a5025c334888f178c0f5ab0940dff7134088affb491d90d9df1");
        Check(Path.Combine(pair, "ner/config.json"), "180ccab037fd6ce70d0cc3d820bfa18b50e75fb66f3157d15964deac348557c7");
        Check(Path.Combine(pair, "ner/document-roles.onnx"), "29cb35f015cdf6d445dcaf73df2486a1f3049c0506bf9fd8b7f6eb60c988a336");
        Check(Path.Combine(pair, "ev/model.onnx"), "2a21be0c03a3db7a4b7e0cb9953299b369817a1630d997bad2bcd4697c5bd422");
        Check(Path.Combine(pair, "ev/config.json"), "d3a7a339d28a27734b89f43b2ec4c9b90b89d2eb4c175a43612de2b0d2c6fed5");
        foreach (var head in new[] { "ner", "ev" })
            Check(Path.Combine(pair, head, "vocab.txt"), "45bbac6b341c319adc98a532532882e91a9cefc0329aa57bac9ae761c27b291c");
    }
}
