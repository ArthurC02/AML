using System.Text.Json;
using System.Text.Json.Serialization;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Infra.PublicTextReading.Onnx.StageModels;

namespace Aml.StageEval;

internal static class SecondLookReplay
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        Converters = { new JsonStringEnumConverter<LegalStage>(allowIntegerValues: false) },
    };

    internal sealed record Person(string Set, string Doc, string Pid, string[] Forms, string Text,
        LegalStage A, LegalStage B, LegalStage? First, LegalStage? Standing, Call[] Asked);
    internal sealed record Call(string Kind, string Fact, string Question, string Passage, string Quote,
        int? Round = null, string? Answer = null, string? Subject = null, string? Happened = null);
    internal sealed record Difference(string Kind, int? Round, int? ExpectedLength, int ActualLength, int? FirstDifference);
    internal sealed record Result(string Set, string Doc, string Pid, LegalStage? ExpectedProposed, LegalStage? ActualProposed,
        LegalStage? ExpectedStanding, LegalStage? ActualStanding, int Questions, List<Difference> Differences);
    private sealed record Options(string Input, string Embedding, string? OutputFile);

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            return await ExecuteAsync(args);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            Console.Error.WriteLine("Missing input or embedding model.");
            return 2;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.Error.WriteLine($"Second look replay failed ({ex.GetType().Name}).");
            return 1;
        }
    }

    private static async Task<int> ExecuteAsync(string[] args)
    {
        if (args is [_, "--selfcheck"])
            return await RunSelfCheckAsync();
        var options = ParseOptions(args);
        if (options is null)
            return 2;
        var results = await ReplayFileAsync(options);
        if (options.OutputFile is not null)
            WriteDiagnostics(options.OutputFile, results);
        PrintSummary(results);
        return 0;
    }

    private static async Task<int> RunSelfCheckAsync()
    {
        await SecondLookReplayCheck.RunAsync();
        Console.WriteLine("selfcheck passed");
        return 0;
    }

    private static Options? ParseOptions(string[] args)
    {
        if (args.Length is < 3 or > 4 || !args[2].StartsWith("embedding=", StringComparison.Ordinal) || args[2].Length == 10 ||
            args.Length == 4 && (!args[3].StartsWith("out=", StringComparison.Ordinal) || args[3].Length == 4))
        {
            Console.Error.WriteLine("usage: second-look-replay <replay.jsonl> embedding=<dir> [out=<dir>]");
            return null;
        }
        var input = args[1];
        if (!File.Exists(input))
            return null;
        var file = args.Length == 4 ? Path.GetFullPath(Path.Combine(args[3][4..], "persons.jsonl")) : null;
        if (file is not null && (Path.GetFullPath(input).Equals(file, StringComparison.OrdinalIgnoreCase) || Path.Exists(file)))
        {
            Console.Error.WriteLine("Diagnostic output already exists.");
            return null;
        }
        return new(input, args[2][10..], file);
    }

    private static async Task<List<Result>> ReplayFileAsync(Options options)
    {
        using var embedding = new OnnxStageEmbedding(options.Embedding);
        var results = new List<Result>();
        foreach (var line in File.ReadLines(options.Input))
        {
            var person = JsonSerializer.Deserialize<Person>(line, Json) ?? throw new InvalidDataException();
            results.Add(await ReplayAsync(person, embedding));
        }
        return results;
    }

    private static void WriteDiagnostics(string file, List<Result> results)
    {
        var dir = Path.GetDirectoryName(file)!;
        Directory.CreateDirectory(dir);
        var temporary = Path.Combine(dir, Path.GetRandomFileName());
        var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            using (var writer = new StreamWriter(output))
                foreach (var result in results)
                    writer.WriteLine(Diagnostic(result));
            File.Move(temporary, file);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    private static void PrintSummary(List<Result> results)
    {
        var differences = results.SelectMany(r => r.Differences).ToList();
        var questions = results.Sum(r => r.Questions);
        Console.WriteLine($"persons {results.Count}, asked {results.Count(r => r.Questions > 0)}, questions {questions}, matched {questions - differences.Count}");
        Console.WriteLine($"persons with mismatches {results.Count(r => r.Differences.Count > 0)}, proposed equal {results.Count(r => r.ExpectedProposed == r.ActualProposed)}, standing equal {results.Count(r => r.ExpectedStanding == r.ActualStanding)}");
        Console.WriteLine($"mismatches fact round 1 {differences.Count(d => d is { Kind: "fact", Round: 1 })}, fact round 2 {differences.Count(d => d is { Kind: "fact", Round: 2 })}, verify {differences.Count(d => d.Kind == "verify")}");
    }

    private static string Diagnostic(Result r)
    {
        var first = r.Differences.FirstOrDefault();
        return JsonSerializer.Serialize(new
        {
            r.Set,
            r.Doc,
            r.Pid,
            r.ExpectedProposed,
            r.ActualProposed,
            r.ExpectedStanding,
            r.ActualStanding,
            Mismatches = r.Differences.Count,
            ExpectedLength = first?.ExpectedLength,
            ActualLength = first?.ActualLength,
            FirstDifference = first?.FirstDifference,
        }, Json);
    }

    internal static async Task<Result> ReplayAsync(Person person, IStageEmbedding embedding)
    {
        var session = new ReplaySession(person.Asked.Select(c => c with { Passage = TextFolding.ForReading(c.Passage) }).ToArray());
        var plan = SecondLook.Plan([new(person.Text, person.B, person.A, person.A)], person.Forms).Single();
        var (proposal, entry, failure) = plan is null ? default : await SecondLook.ReadAsync(plan, embedding, session.AskAsync, CancellationToken.None);
        if (failure is not null)
            throw new InvalidOperationException("Second look failed during replay.", failure);
        return new(person.Set, person.Doc, person.Pid, person.First, proposal, person.Standing, entry?.Stage, session.Questions, session.Differences);
    }

    private sealed class ReplaySession(Call[] calls)
    {
        private readonly Dictionary<string, int> rounds = new(StringComparer.Ordinal);

        internal int Questions { get; private set; }
        internal List<Difference> Differences { get; } = [];

        internal Task<SecondLookReply?> AskAsync(SecondLookQuestion q, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Questions++;
            var kind = q.Verify ? "verify" : "fact";
            int? round = q.Verify ? null : rounds[q.Question] = rounds.GetValueOrDefault(q.Question) + 1;
            var candidates = calls.Where(c => c.Fact != "role" && c.Kind == kind && c.Question == q.Question);
            var match = candidates.FirstOrDefault(c => c.Passage == q.Passage && c.Round == round)
                ?? candidates.FirstOrDefault(c => c.Passage == q.Passage);
            if (match is null)
                return RecordMismatch(candidates, kind, round, q.Passage);
            SecondLookReply reply = q.Verify
                ? new SecondLookReply.Verification(match.Subject!, match.Happened!, match.Quote)
                : new SecondLookReply.Fact(match.Answer!, match.Quote);
            return Task.FromResult<SecondLookReply?>(reply);
        }

        private Task<SecondLookReply?> RecordMismatch(IEnumerable<Call> candidates, string kind, int? round, string passage)
        {
            var expected = candidates.FirstOrDefault(c => c.Round == round)?.Passage;
            Differences.Add(new(kind, round, expected?.Length, passage.Length, FirstDifference(expected, passage)));
            return Task.FromResult<SecondLookReply?>(null);
        }
    }

    private static int? FirstDifference(string? expected, string actual)
    {
        if (expected is null)
            return null;
        var i = 0;
        while (i < expected.Length && i < actual.Length && expected[i] == actual[i])
            i++;
        return i;
    }
}
