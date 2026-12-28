using System.Security.Cryptography;
using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;

internal static partial class NewsGate
{
    private sealed record EvidenceRow(int Document, int Profile, string Digest, string[] Labels, Counts Expected);

    private static string DecisionDigest(IEnumerable<Fact> facts)
    {
        var ordered = facts.Distinct().OrderBy(f => f.Id, StringComparer.Ordinal).ThenBy(f => f.Role, StringComparer.Ordinal)
            .ThenBy(f => f.Label, StringComparer.Ordinal).Select(f => new[] { f.Id, f.Role, f.Label }).ToArray();
        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(ordered)));
    }

    private static bool SameDecision(EvidenceRow expected, Counts actual, string digest, HashSet<string> labels) =>
        actual == expected.Expected && digest == expected.Digest && labels.SetEquals(expected.Labels);

    internal static void EvidenceSelfTest()
    {
        Fact first = new("a", "Suspect", "Arrest"), second = new("b", "Suspect", "Fine");
        var digest = DecisionDigest([first, second]);
        Counts counts = new(1, 1, 0);
        EvidenceRow row = new(0, 0, digest, ["Arrest"], counts);
        if (!SameDecision(row, counts, DecisionDigest([second, first, first]), ["Arrest"]) ||
            SameDecision(row, counts, DecisionDigest([first with { Id = "b" }, second]), ["Arrest"]) ||
            SameDecision(row, counts, DecisionDigest([first with { Role = "Other" }, second]), ["Arrest"]) ||
            SameDecision(row, counts, digest, ["Fine"]) || SameDecision(row, new(2, 0, 0), digest, ["Arrest"]))
            throw new InvalidDataException();
    }

    internal static void EvidenceParity()
    {
        var train = Environment.GetEnvironmentVariable("AML_TRAIN") ?? throw new InvalidOperationException();
        var data = Environment.GetEnvironmentVariable("AML_DATA") ?? throw new InvalidOperationException();
        var root = Path.Combine(train, "measurements", "wi07-live536");
        var evidence = Path.Combine(root, "evidence");
        var pair = Path.Combine(train, "measurements", "wi07-joint568", "ner568-event43");
        VerifyEvidence(evidence, pair);
        var path = Check(Path.Combine(root, "reference.json"), "ce9674c20be727730edeae7623d450b9b4ae7f538a73bf47c4110558fd56603d");
        var expected = JsonSerializer.Deserialize<EvidenceRow[]>(File.ReadAllBytes(path))!
            .ToDictionary(row => (row.Document, row.Profile));
        if (expected.Count != 491) throw new InvalidDataException();
        using var model = new OnnxNewsModel(pair, evidence);
        var measured = new EvidenceInputs(model);
        var run = new Comparison(expected, measured);
        foreach (var split in new[] { Dev, Dev2 })
        {
            var (docs, gold) = LoadDevelopment(train, data, split, Detail.Labels);
            run.CheckSplit(split, docs, gold);
        }
        run.Report();
    }
    private sealed class Comparison(Dictionary<(int, int), EvidenceRow> expected, EvidenceInputs measured)
    {
        private int index, differences;
        public void CheckSplit(Split split, List<Doc> docs, Dictionary<string, Reference> gold)
        {
            int profiles = 0;
            Counts profile = default, strict = default;
            foreach (var doc in docs)
            {
                var reference = gold[doc.Name];
                var perPerson = CheckProfiles(doc, reference);
                profiles += perPerson.Number;
                profile += perPerson.Total;
                strict += Automatic(doc, reference);
                Progress(++index, differences);
            }
            Console.WriteLine($"{split.Name} Profile n={profiles} {profile}");
            Console.WriteLine($"{split.Name} Automatic n={docs.Count} {strict}");
        }
        private static void Progress(int index, int differences)
        {
            if (index == 1 || index % 10 == 0) Console.Error.WriteLine($"documents={index} differences={differences}");
        }
        private (int Number, Counts Total) CheckProfiles(Doc doc, Reference reference)
        {
            Counts profile = default;
            int ordinal = 0;
            foreach (var (_, names, ids) in Profiles(doc))
            {
                var reading = NewsModelReading.Read(doc.Document, names, measured);
                var labels = Labels(reading);
                var digest = DecisionDigest(labels.Select(label => new Fact("", "", label)));
                var counts = reference.Profile(ids, labels);
                Compare(ordinal++, counts, digest, labels);
                profile += counts;
            }
            return (ordinal, profile);
        }
        private Counts Automatic(Doc doc, Reference reference)
        {
            var all = NewsModelReading.Read(doc.Document, [], measured);
            var facts = AutomaticFacts(all, doc);
            var automatic = DecisionDigest(facts);
            facts.ExceptWith(reference.Unknown);
            var result = Count(reference.Gold, facts);
            Compare(-1, result, automatic, []);
            return result;
        }
        public void Report()
        {
            foreach (var (document, person) in expected.Keys.Order())
                Console.Error.WriteLine($"reading={document}/{person} missing");
            differences += expected.Count;
            measured.Report();
            Console.WriteLine($"unread={expected.Count} differences={differences}");
            if (index != 190 || expected.Count != 0 || differences != 0) throw new InvalidDataException();
        }
        private void Compare(int person, Counts actual, string digest, HashSet<string> labels)
        {
            if (!expected.Remove((index, person), out var row))
            {
                differences++;
                Console.Error.WriteLine($"reading={index}/{person} unexpected actual={actual}");
                return;
            }
            if (SameDecision(row, actual, digest, labels)) return;
            differences++;
            Console.Error.WriteLine($"reading={index}/{person} expected={row.Expected} actual={actual} setChanged={row.Digest != digest} auditChanged={!labels.SetEquals(row.Labels)}");
        }
    }
    private static void VerifyEvidence(string evidence, string pair)
    {
        Check(Path.Combine(evidence, "evidence.json"), "c50727a75fbf006df6ab42b5fa0e0f52416e926c697be259e0334aca38abdab2");
        Check(Path.Combine(pair, "ner/config.json"), "180ccab037fd6ce70d0cc3d820bfa18b50e75fb66f3157d15964deac348557c7");
        Check(Path.Combine(pair, "ner/document-roles.onnx"), "29cb35f015cdf6d445dcaf73df2486a1f3049c0506bf9fd8b7f6eb60c988a336");
        Check(Path.Combine(pair, "ev/config.json"), "d3a7a339d28a27734b89f43b2ec4c9b90b89d2eb4c175a43612de2b0d2c6fed5");
        foreach (var head in new[] { "ner", "ev" })
            Check(Path.Combine(pair, head, "vocab.txt"), "45bbac6b341c319adc98a532532882e91a9cefc0329aa57bac9ae761c27b291c");
    }
}
