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

    private sealed record Person(string Set, string Doc, string Pid, string[] Forms, string Text,
        LegalStage A, LegalStage B, LegalStage? First, LegalStage? Standing, Call[] Asked);
    private sealed record Call(string Kind, string Fact, string Question, string Passage, string Quote,
        int? Round = null, string? Answer = null, string? Subject = null, string? Happened = null);
    private sealed record Difference(string Kind, int? Round, int? ExpectedLength, int ActualLength, int? FirstDifference);
    private sealed record Result(string Set, string Doc, string Pid, LegalStage? ExpectedProposed, LegalStage? ActualProposed,
        LegalStage? ExpectedStanding, LegalStage? ActualStanding, int Questions, List<Difference> Differences);

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            if (args is [_, "--selfcheck"])
            {
                await SelfCheckAsync();
                Console.WriteLine("selfcheck passed");
                return 0;
            }
            if (args.Length is < 3 or > 4 || !args[2].StartsWith("embedding=", StringComparison.Ordinal) || args[2].Length == 10 ||
                args.Length == 4 && (!args[3].StartsWith("out=", StringComparison.Ordinal) || args[3].Length == 4))
            {
                Console.Error.WriteLine("usage: second-look-replay <replay.jsonl> embedding=<dir> [out=<dir>]");
                return 2;
            }
            var input = args[1];
            if (!File.Exists(input)) return 2;
            var file = args.Length == 4 ? Path.GetFullPath(Path.Combine(args[3][4..], "persons.jsonl")) : null;
            if (file is not null && (Path.GetFullPath(input).Equals(file, StringComparison.OrdinalIgnoreCase) || Path.Exists(file)))
            {
                Console.Error.WriteLine("Diagnostic output already exists.");
                return 2;
            }
            using var embedding = new OnnxStageEmbedding(args[2][10..]);
            var results = new List<Result>();
            foreach (var line in File.ReadLines(input))
            {
                var person = JsonSerializer.Deserialize<Person>(line, Json) ?? throw new InvalidDataException();
                results.Add(await ReplayAsync(person, embedding));
            }
            if (file is not null)
            {
                var dir = Path.GetDirectoryName(file)!;
                Directory.CreateDirectory(dir);
                var temporary = Path.Combine(dir, Path.GetRandomFileName());
                var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                try
                {
                    using (output)
                    using (var writer = new StreamWriter(output))
                    {
                        foreach (var result in results) writer.WriteLine(Diagnostic(result));
                    }
                    File.Move(temporary, file);
                }
                catch
                {
                    File.Delete(temporary);
                    throw;
                }
            }
            var differences = results.SelectMany(r => r.Differences).ToList();
            var questions = results.Sum(r => r.Questions);
            Console.WriteLine($"persons {results.Count}, asked {results.Count(r => r.Questions > 0)}, questions {questions}, matched {questions - differences.Count}");
            Console.WriteLine($"persons with mismatches {results.Count(r => r.Differences.Count > 0)}, proposed equal {results.Count(r => r.ExpectedProposed == r.ActualProposed)}, standing equal {results.Count(r => r.ExpectedStanding == r.ActualStanding)}");
            Console.WriteLine($"mismatches fact round 1 {differences.Count(d => d is { Kind: "fact", Round: 1 })}, fact round 2 {differences.Count(d => d is { Kind: "fact", Round: 2 })}, verify {differences.Count(d => d.Kind == "verify")}");
            return 0;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            Console.Error.WriteLine("Missing input or embedding model.");
            return 2;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Paths, model messages and malformed input can contain document or person data.
            Console.Error.WriteLine($"Second look replay failed ({ex.GetType().Name}).");
            return 1;
        }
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

    private static async Task<Result> ReplayAsync(Person person, IStageEmbedding embedding)
    {
        var questions = 0;
        var rounds = new Dictionary<string, int>(StringComparer.Ordinal);
        var differences = new List<Difference>();
        var calls = person.Asked.Select(c => c with { Passage = TextFolding.ForReading(c.Passage) }).ToArray();
        var plan = SecondLook.Plan([new(person.Text, person.B, person.A, person.A)], person.Forms).Single();
        Exception? failure = null;
        var (proposal, entry) = plan is null ? default
            : await SecondLook.ReadAsync(plan, embedding, Ask, CancellationToken.None, ex => failure = ex);
        if (failure is not null) throw new InvalidOperationException("Second look failed during replay.", failure);
        return new(person.Set, person.Doc, person.Pid, person.First, proposal, person.Standing, entry?.Stage, questions, differences);

        Task<SecondLookReply?> Ask(SecondLookQuestion q, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            questions++;
            var kind = q.Verify ? "verify" : "fact";
            int? round = null;
            if (!q.Verify) round = rounds[q.Question] = rounds.GetValueOrDefault(q.Question) + 1;
            var candidates = calls.Where(c => c.Fact != "role" && c.Kind == kind && c.Question == q.Question);
            // Core plans its passages from folded text; recordings may predate that change.
            var match = candidates.FirstOrDefault(c => c.Passage == q.Passage && c.Round == round)
                ?? candidates.FirstOrDefault(c => c.Passage == q.Passage);
            if (match is null)
            {
                var expected = candidates.FirstOrDefault(c => c.Round == round)?.Passage;
                differences.Add(new(kind, round, expected?.Length, q.Passage.Length, FirstDifference(expected, q.Passage)));
                return Task.FromResult<SecondLookReply?>(null);
            }
            SecondLookReply reply = q.Verify
                ? new SecondLookReply.Verification(match.Subject!, match.Happened!, match.Quote)
                : new SecondLookReply.Fact(match.Answer!, match.Quote);
            return Task.FromResult<SecondLookReply?>(reply);
        }
    }

    private static int? FirstDifference(string? expected, string actual)
    {
        if (expected is null) return null;
        var i = 0;
        while (i < expected.Length && i < actual.Length && expected[i] == actual[i]) i++;
        return i;
    }

    private sealed class FlatEmbedding : IStageEmbedding
    {
        public IReadOnlyList<float[]> Embed(IReadOnlyList<string> inputs, CancellationToken ct) =>
            inputs.Select(_ => new float[] { 1 }).ToArray();
    }

    private static async Task SelfCheckAsync()
    {
        const string name = "張文華", text = name + "遭通緝。";
        var fact = new Call("fact", "wanted", "這段文字是否記載此人已遭通緝（已發布通緝）？", text, text, 1, "yes");
        var verify = new Call("verify", "wanted", "這段文字是否寫出此人已遭通緝（已發布通緝）？", text, text, Subject: "yes", Happened: "happened");
        var person = new Person("set", "doc", "person", [name], text, LegalStage.Wanted, LegalStage.Unknown,
            LegalStage.Wanted, LegalStage.Wanted, [fact, verify]);
        var embedding = new FlatEmbedding();
        var exact = await ReplayAsync(person, embedding);
        const string original = "\uF9E1\uFF21遭通緝。";
        var folded = await ReplayAsync(person with
        {
            Text = original,
            Forms = ["李A"],
            Asked = [
                fact with { Round = 2, Answer = "no", Passage = "李A遭通緝。", Quote = original },
                fact with { Passage = original, Quote = original }, verify with { Passage = original, Quote = original },
            ],
        }, embedding);
        var changed = await ReplayAsync(person with { Asked = [fact, verify with { Passage = text + " " }] }, embedding);
        var wrong = await ReplayAsync(person with { Asked = [fact with { Question = "other" }, fact with { Kind = "verify" }] }, embedding);
        var skipped = await ReplayAsync(person with { A = LegalStage.Unknown }, embedding);
        var secondPassage = string.Join(' ', Enumerable.Repeat(text, 3));
        var retry = await ReplayAsync(person with
        {
            Text = string.Concat(Enumerable.Repeat(text, 10)),
            Asked = [fact with { Answer = "not_stated", Passage = string.Join(' ', Enumerable.Repeat(text, 7)) },
                fact with { Round = 2, Passage = "!" + secondPassage }],
        }, embedding);
        if (exact is not { Questions: 2, Differences.Count: 0, ActualProposed: LegalStage.Wanted, ActualStanding: LegalStage.Wanted } ||
            folded is not { Questions: 2, Differences.Count: 0, ActualProposed: LegalStage.Wanted, ActualStanding: LegalStage.Wanted } ||
            changed is not { Questions: 2, ActualProposed: LegalStage.Wanted, ActualStanding: null } ||
            !changed.Differences.SequenceEqual([new Difference("verify", null, text.Length + 1, text.Length, text.Length)]) ||
            wrong is not { Questions: 1, ActualProposed: null, ActualStanding: null } ||
            !wrong.Differences.SequenceEqual([new Difference("fact", 1, null, text.Length, null)]) ||
            skipped is not { Questions: 0, Differences.Count: 0, ActualProposed: null, ActualStanding: null } ||
            retry.Questions != 2 || !retry.Differences.SequenceEqual([new Difference("fact", 2, secondPassage.Length + 1, secondPassage.Length, 0)]))
            throw new InvalidOperationException("Selfcheck failed.");
    }
}
