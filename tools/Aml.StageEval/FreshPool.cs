using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;
using Aml.Infra.PublicTextReading.Onnx.StageModels;

namespace Aml.StageEval;

internal static class FreshPool
{
    private sealed record Entry(string Id, string Path, string Sha256);
    private sealed record Suspect(string Id, string[] Forms);
    private sealed record Input(string Doc, string Text, Suspect[] Persons);
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static int Run(string[] args)
    {
        try
        {
            if (args is ["fresh-set", var manifest, var hash, var models, var directory])
                Build(manifest, hash, models, directory);
            else if (args is ["fresh-readers", var set, var answers, var classifier, var output])
                Read(set, answers, classifier, output);
            else
                return 2;
            return 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.Error.WriteLine($"Fresh pool failed ({ex.GetType().Name}).");
            return 1;
        }
    }

    private static void Check(byte[] bytes, string hash)
    {
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
    }

    private static string Decode(byte[] bytes)
    {
        var start = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
        return new UTF8Encoding(false, true).GetString(bytes, start, bytes.Length - start);
    }

    private static void Build(string manifest, string hash, string models, string directory)
    {
        var docs = Documents(manifest, hash);
        using var model = new OnnxNewsModel(models);
        var inputs = docs.Select(d => Extract(d.Id, d.Text, model)).ToList();
        var empty = inputs.Where(i => i.Persons.Length == 0).Select(i => i.Doc).ToList();
        var set = inputs.Where(i => i.Persons.Length > 0).Select(i => JsonSerializer.Serialize(i, Json)).ToList();
        Directory.CreateDirectory(directory);
        var output = Path.Combine(directory, "fresh1.jsonl");
        var excluded = Path.Combine(directory, "no_person.txt");
        if (File.Exists(output)) throw new IOException();
        if (!File.Exists(excluded)) WriteNew(excluded, empty);
        else if (!File.ReadLines(excluded).SequenceEqual(empty)) throw new InvalidDataException();
        WriteNew(output, set);
        Console.WriteLine($"documents {docs.Count}, with suspects {set.Count}, without {empty.Count}");
    }

    private static Input Extract(string id, string text, OnnxNewsModel model)
    {
        var found = DocumentReadings.Find(new(DocumentId.Of(id), text), model);
        var people = found.Read(found.News).Persons.Where(p => p.Party == NewsParty.Suspect)
            .Select((p, i) => new Suspect((i + 1).ToString(CultureInfo.InvariantCulture),
                p.Forms.Prepend(p.Name).Distinct(StringComparer.Ordinal).ToArray())).ToArray();
        return new Input(id, text, people);
    }

    private static List<(string Id, string Text)> Documents(string manifest, string hash)
    {
        var bytes = File.ReadAllBytes(manifest);
        Check(bytes, hash);
        var docs = new List<(string Id, string Text)>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        using var lines = new StringReader(Decode(bytes));
        while (lines.ReadLine() is { } line)
        {
            var entry = JsonSerializer.Deserialize<Entry>(line, Json)!;
            docs.Add((entry.Id, VerifiedText(entry, ids)));
        }
        return docs;
    }

    private static string VerifiedText(Entry entry, HashSet<string> ids)
    {
        if (!ids.Add(entry.Id) || !entry.Path.EndsWith(".main.txt", StringComparison.Ordinal))
            throw new InvalidDataException();
        var text = File.ReadAllBytes(entry.Path);
        Check(text, entry.Sha256);
        return Decode(text);
    }

    private static void WriteNew(string path, IEnumerable<string> lines)
    {
        var pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllLines(pending, lines);
            File.Move(pending, path);
        }
        finally
        {
            File.Delete(pending);
        }
    }

    private static void Read(string set, string answers, string classifier, string output)
    {
        if (!File.Exists(answers)) throw new FileNotFoundException();
        using var stage = new OnnxStageClassifier(classifier);
        var replay = new ReplayStageReader(answers);
        var rows = new List<string> { "doc\tid\trules\tclassifier\tllm" };
        var docs = File.ReadLines(set).Select(line => JsonSerializer.Deserialize<Input>(line, Json)!);
        foreach (var (doc, person) in docs.SelectMany(d => d.Persons, (d, p) => (d, p)))
        {
            var profile = MeasurementProfile.For(person.Forms);
            var reading = replay.Read(stage, (doc.Doc, person.Id), new([doc.Text], profile.Names));
            var readers = SourceConditions.Determine(new(profile, false, ListFlags.None), reading, DateOnly.FromDateTime(DateTime.UtcNow)).Single().StageReaders;
            string Of(string name) => readers?.FirstOrDefault(r => r.Reader == name)?.Stage?.ToString() ?? "MISSING";
            rows.Add(string.Join('\t', doc.Doc, person.Id, Of("rules"), Of("classifier"), Of("llm")));
        }
        WriteNew(output, rows);
        Console.WriteLine($"persons {rows.Count - 1}");
    }
}
