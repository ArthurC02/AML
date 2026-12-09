using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Screening.Stage;

namespace Aml.Infra.Models;

/// <summary>
/// The large language model reader (Gemma 4 through Ollama's /api/chat, watchlist-and-adverse-information.md#three-readers):
/// one call per document with the fixed prompt (Models/stage-prompt.txt, as measured), the Profile person as person 1 with
/// the Profile's names, and a JSON schema the answer must follow. Only the news text and the Profile's names are sent
/// (system-overview.md#security-and-privacy). A well-formed answer without a known stage for person 1 (an empty persons list included) is the
/// model's answer UNKNOWN. A failure throws, one exception type per kind: <see cref="TimeoutException"/> (the client's Timeout
/// or the call's own limit), <see cref="HttpRequestException"/> (an HTTP error status or a transport error),
/// <see cref="InvalidDataException"/> (a reply that cannot be read). The vote takes a throwing reader as a missing answer:
/// UNKNOWN with STAGE_READER_NO_ANSWER (<c>StageVote</c>). Infra has no logger: the host logs the missing answer with the
/// exception's type name (Aml.Api.LoggingStageReader), never its message.
/// </summary>
/// <param name="http">A client whose BaseAddress is the Ollama endpoint and whose Timeout is the reader's timeout.</param>
/// <param name="time">The clock a synchronous call's own limit runs on; the system clock when null.</param>
public sealed class OllamaStageReader(HttpClient http, string model, TimeProvider? time = null) : IStageReader
{
    // As the measured run sent them (job45): a long document keeps its first 10,000 and last 6,000 characters.
    internal const int LongText = 16000, Head = 10000, Tail = 6000;
    internal const string CutMark = "\n（中間省略）\n";
    private const string PersonId = "1";

    internal static readonly string Prompt = LoadPrompt("stage-prompt.txt");

    private static readonly string[] Stages = ["CONVICTED", "ACQUITTED", "DISMISSED", "INDICTED", "WANTED", "ALLEGED", "UNKNOWN"];

    public string Name => StageReaderNames.LanguageModel;

    public StageAnswer? Read(string text, IReadOnlyList<string> names) => Read(text, names, Timeout.InfiniteTimeSpan);

    /// <summary>One call cut off after <paramref name="timeout"/> as well as the client's Timeout: what is left of a Case's
    /// language-model budget (BudgetedStageReader).</summary>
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

    /// <summary>As <see cref="Read(string, IReadOnlyList{string}, TimeSpan)"/>, awaited: no thread waits for the model
    /// (CaseService reads a Case's answers this way before its analysis). The caller's <paramref name="ct"/> reaches the
    /// call: its cancellation throws <see cref="OperationCanceledException"/>, not a <see cref="TimeoutException"/>.</summary>
    public async Task<StageAnswer?> ReadAsync(string text, IReadOnlyList<string> names, TimeSpan timeout, CancellationToken ct) =>
        Parse(await PostChatAsync(http, Body(text, names), timeout, TimeoutMessage, ct).ConfigureAwait(false));

    /// <summary>One awaited call of /api/chat with <paramref name="body"/>, cut off after <paramref name="timeout"/>: the reply's
    /// text. The limit (or the client's Timeout) throws a <see cref="TimeoutException"/> with <paramref name="timeoutMessage"/>;
    /// the caller's <paramref name="ct"/> throws <see cref="OperationCanceledException"/>.</summary>
    internal static async Task<string> PostChatAsync(HttpClient http, JsonObject body, TimeSpan timeout, string timeoutMessage, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            using var request = ChatRequest(body);
            using var response = await http.SendAsync(request, limit.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false));
            return await reader.ReadToEndAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException(timeoutMessage);
        }
    }

    private HttpRequestMessage Request(string text, IReadOnlyList<string> names) => ChatRequest(Body(text, names));

    private static HttpRequestMessage ChatRequest(JsonObject body) => new(HttpMethod.Post, "api/chat")
    {
        Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
    };

    private const string TimeoutMessage = "The language model did not answer in time";

    private static TimeoutException TimedOut() => new(TimeoutMessage);

    private static StageAnswer Parse(string reply)
    {
        var content = ReadMessageContent(reply);
        try
        {
            return Answer(content);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw UnreadableReply();
        }
    }

    internal static string ReadMessageContent(string reply)
    {
        try
        {
            using var outer = JsonDocument.Parse(reply);
            return outer.RootElement.GetProperty("message").GetProperty("content").GetString() ?? throw UnreadableReply();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw UnreadableReply();
        }
    }

    // The underlying exception may quote the reply.
    private static InvalidDataException UnreadableReply() => new("The language model's reply cannot be read");

    /// <summary>The request body: model, prompt, no streaming, the answer's JSON schema, deterministic options, no thinking.</summary>
    internal JsonObject Body(string text, IReadOnlyList<string> names)
    {
        if (text.Length > LongText) text = text[..Head] + CutMark + text[^Tail..];
        var persons = PersonId + "：" + string.Join("、", names.Where(n => n.Length > 0).Distinct(StringComparer.Ordinal));
        var prompt = Prompt.Replace("{{PERSONS}}", persons, StringComparison.Ordinal).Replace("{{TEXT}}", text, StringComparison.Ordinal);
        return ChatBody(model, prompt, Schema());
    }

    internal static JsonObject ChatBody(string model, string prompt, JsonObject schema, int contextTokens = 24576, int answerTokens = 4096) => new()
    {
        ["model"] = model,
        ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = prompt }),
        ["stream"] = false,
        ["format"] = schema,
        ["options"] = new JsonObject { ["temperature"] = 0, ["seed"] = 1, ["num_ctx"] = contextTokens, ["num_predict"] = answerTokens },
        ["think"] = false,
    };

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
                        ["stage"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. Stages.Select(s => (JsonNode)s)]) },
                        ["quote"] = new JsonObject { ["type"] = "string" },
                    },
                },
            },
        },
    };

    // Ollama's reply holds the model's JSON as text in message.content; the first entry for person 1 with a known stage counts.
    // A reply that follows the schema but holds no entry for person 1 (an empty list included) is the model's answer that it
    // read no stage: UNKNOWN. A reply that does not parse, lacks persons, or gives person 1 only a stage outside the schema
    // cannot be read (InvalidDataException), and so is missing.
    private static StageAnswer Answer(string content)
    {
        using var inner = JsonDocument.Parse(content);
        var unreadable = false;
        foreach (var person in inner.RootElement.GetProperty("persons").EnumerateArray())
        {
            var id = person.TryGetProperty("id", out var i) ? i.ToString() : "";
            if (id != PersonId) continue;
            var stage = person.TryGetProperty("stage", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            if (stage is null || !Stages.Contains(stage)) { unreadable = true; continue; }
            var quote = person.TryGetProperty("quote", out var q) ? q.ToString() : "";
            return new(Enum.Parse<LegalStage>(stage, ignoreCase: true), quote.Length > 0 ? quote : null);
        }
        return unreadable ? throw new InvalidOperationException("No known stage for person 1") : new(LegalStage.Unknown);
    }

    internal static string LoadPrompt(string file)
    {
        using var stream = typeof(OllamaStageReader).Assembly.GetManifestResourceStream("Models." + file)
            ?? throw new InvalidOperationException($"Embedded resource Models.{file} is missing");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal); // a checkout with CRLF line ends still sends the measured prompt
    }
}
