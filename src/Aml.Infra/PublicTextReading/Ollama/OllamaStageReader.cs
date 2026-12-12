using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Stages;

namespace Aml.Infra.PublicTextReading.Ollama;

/// <summary>The language model reader (watchlist-and-adverse-information.md#three-readers). Only the news text and the
/// Profile's names are sent (system-overview.md#security-and-privacy). A failure throws one exception type per kind; the
/// host's stage-reader logging writes its type name, never its message, which may quote the reply.</summary>
public sealed class OllamaStageReader(HttpClient http, string model, TimeProvider? time = null) : IStageReader
{
    // As the measured run sent them (watchlist-and-adverse-information.md#three-readers).
    internal const int LongText = 16000, Head = 10000, Tail = 6000;
    internal const string CutMark = "\n（中間省略）\n";
    private const string PersonId = "1";

    internal static readonly string Prompt = OllamaChat.LoadPrompt("stage-prompt.txt");

    private static readonly string[] Stages = ["CONVICTED", "ACQUITTED", "DISMISSED", "INDICTED", "WANTED", "ALLEGED", "UNKNOWN"];

    public string Name => StageReaderNames.LanguageModel;

    public StageAnswer? Read(string text, IReadOnlyList<string> names) => Read(text, names, Timeout.InfiniteTimeSpan);

    /// <summary><paramref name="timeout"/>: what is left of a Case's language-model budget (BudgetedStageReader).</summary>
    public StageAnswer? Read(string text, IReadOnlyList<string> names, TimeSpan timeout)
    {
        string reply;
        try
        {
            using var limit = new CancellationTokenSource(timeout, time ?? TimeProvider.System);
            using var request = Request(text, names);
            using var response = http.Send(request, limit.Token);
            response.EnsureSuccessStatusCode(); // HttpRequestException, as a transport error
            using var reader = new StreamReader(response.Content.ReadAsStream(limit.Token));
            reply = reader.ReadToEnd();
        }
        catch (OperationCanceledException)
        {
            // No caller token reaches here: a cancellation is the client's Timeout or the call's own limit.
            throw TimedOut();
        }
        return Parse(reply);
    }

    /// <summary>The caller's cancellation throws <see cref="OperationCanceledException"/>, not a <see cref="TimeoutException"/>.</summary>
    public async Task<StageAnswer?> ReadAsync(string text, IReadOnlyList<string> names, TimeSpan timeout, CancellationToken ct) =>
        Parse(await OllamaChat.PostAsync(http, Body(text, names), timeout, TimeoutMessage, ct).ConfigureAwait(false));

    private HttpRequestMessage Request(string text, IReadOnlyList<string> names) => OllamaChat.Request(Body(text, names));

    private const string TimeoutMessage = "The language model did not answer in time";

    private static TimeoutException TimedOut() => new(TimeoutMessage);

    private static StageAnswer Parse(string reply)
    {
        var content = OllamaChat.ReadMessageContent(reply);
        try
        {
            return Answer(content);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw OllamaChat.UnreadableReply();
        }
    }

    internal JsonObject Body(string text, IReadOnlyList<string> names)
    {
        if (text.Length > LongText) text = text[..Head] + CutMark + text[^Tail..];
        var persons = PersonId + "：" + string.Join("、", names.Where(n => n.Length > 0).Distinct(StringComparer.Ordinal));
        var prompt = Prompt.Replace("{{PERSONS}}", persons, StringComparison.Ordinal).Replace("{{TEXT}}", text, StringComparison.Ordinal);
        return OllamaChat.Body(model, prompt, Schema());
    }

    private static JsonObject Schema() => new()
    {
        ["type"] = "object",
        ["required"] = new JsonArray("persons"),
        ["properties"] = new JsonObject
        {
            ["persons"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["required"] = new JsonArray("id", "stage", "quote"),
                    ["properties"] = new JsonObject
                    {
                        ["id"] = new JsonObject { ["type"] = "string" },
                        ["stage"] = OllamaChat.Choice(Stages),
                        ["quote"] = new JsonObject { ["type"] = "string" },
                    },
                },
            },
        },
    };

    // No entry for person 1 is the model's answer UNKNOWN; only a stage outside the schema is unreadable, and so missing.
    private static StageAnswer Answer(string content)
    {
        using var inner = JsonDocument.Parse(content);
        var personOne = inner.RootElement.GetProperty("persons").EnumerateArray().Where(p => (p.TryGetProperty("id", out var i) ? i.ToString() : "") == PersonId);
        var (person, stage) = personOne.Select(p => (Person: p, Stage: KnownStage(p))).FirstOrDefault(x => x.Stage is not null);
        if (stage is not null) return new(Enum.Parse<LegalStage>(stage, ignoreCase: true), Quote(person));
        return personOne.Any() ? throw new InvalidOperationException("No known stage for person 1") : new(LegalStage.Unknown);
    }

    private static string? KnownStage(JsonElement person) =>
        person.TryGetProperty("stage", out var s) && s.ValueKind == JsonValueKind.String && Stages.Contains(s.GetString()) ? s.GetString() : null;

    private static string? Quote(JsonElement person) =>
        (person.TryGetProperty("quote", out var q) ? q.ToString() : "") is { Length: > 0 } quote ? quote : null;
}
