using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.JudicialYuan;

public sealed class JudgmentApi(HttpClient http, JudgmentApiSettings settings, TimeProvider clock) : IPublicJudgments, IDisposable
{
    public const string HttpClientName = "aml-judgments";

    private const int ListedAfterDays = 7;

    private const string RefusedAccount = "驗證失敗";
    private const string NoSuchJudgment = "查無資料";

    private static readonly (TimeOnly Opens, TimeOnly Closes) Hours = (new(0, 5), new(5, 55));

    private static readonly TimeSpan Taipei = TimeSpan.FromHours(8);

    private static readonly TimeSpan TokenKept = TimeSpan.FromHours(5.5);

    public static readonly TimeSpan RefusedFor = TimeSpan.FromHours(1);

    private sealed record Grant(string? Token, string? Problem, DateTimeOffset Until);

    private sealed record Reply(JsonElement Json, string? Hash, string? Problem = null, bool Retryable = true);

    private readonly SemaphoreSlim gate = new(1, 1);
    private Task<Grant> granted = Task.FromResult(new Grant(null, null, DateTimeOffset.MinValue));

    public void Dispose() => gate.Dispose();

    public static HttpMessageHandler Handler() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    };

    public static void Configure(HttpClient client)
    {
        client.BaseAddress = new Uri("https://data.judicial.gov.tw/jdg/api/");
        client.Timeout = TimeSpan.FromSeconds(60);
        client.MaxResponseContentBufferSize = 20 * 1024 * 1024;
    }

    public string AddressOf(JudgmentId id) =>
        PageUrl.Read($"https://judgment.judicial.gov.tw/FJUD/data.aspx?ty=JD&id={Uri.EscapeDataString(id.Value)}").Canonical ?? throw new InvalidOperationException("A judgment's address is no URL.");

    private DateTimeOffset Now => clock.GetUtcNow().ToOffset(Taipei);

    public async Task<JudgmentChanges> ChangedAsync(CancellationToken ct)
    {
        var listedNow = DateOnly.FromDateTime(Now.DateTime).AddDays(-ListedAfterDays);
        var reply = await AskAsync("JList", t => new { token = t }, ct).ConfigureAwait(false);
        if (reply.Problem is { } problem) return problem == JudgmentProblems.Withdrawn ? new([], AskedFor: listedNow) : new([], problem);
        return Days(reply.Json) is { } days ? new(days, AskedFor: listedNow) : new([], JudgmentProblems.AnswerUnreadable);
    }

    private static List<ChangedDay>? Days(JsonElement list)
    {
        if (list.ValueKind != JsonValueKind.Array) return null;
        var days = list.EnumerateArray().Select(Day).ToList();
        return days.Contains(null) ? null : [.. days.OfType<ChangedDay>().GroupBy(d => d.Day).Select(d => Day(d.Key, [.. d.SelectMany(x => x.Ids)]))];
    }

    private static ChangedDay? Day(JsonElement entry) =>
        DateOnly.TryParseExact(Text(entry, "date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
        && entry.TryGetProperty("list", out var ids) && ids.ValueKind == JsonValueKind.Array && ids.EnumerateArray().All(id => id.ValueKind == JsonValueKind.String)
            ? Day(day, [.. ids.EnumerateArray().Select(id => id.GetString()!)]) : null;

    private static ChangedDay Day(DateOnly day, IReadOnlyList<string> ids) => new(day, new(day.AddDays(1), TimeOnly.MinValue, Taipei), ids);

    public async Task<PageFetch> FetchAsync(JudgmentId id, CancellationToken ct)
    {
        var reply = await AskAsync("JDoc", t => new { token = t, j = id.Value }, ct).ConfigureAwait(false);
        if (reply.Problem is { } problem) return Without(problem, reply.Retryable);
        if (!JudgmentId.TryParse(Text(reply.Json, "JID"), out var given) || given != id || !reply.Json.TryGetProperty("JFULLX", out var full) || Text(full, "JFULLCONTENT") is not { } text)
            return Without(JudgmentProblems.AnswerUnreadable, retryable: true);
        var refused = Refusal(text);
        var fetched = new PageFetch(AddressOf(id), "application/json", reply.Hash, Text(reply.Json, "JTITLE"), Text: null, refused);
        return refused is not null ? fetched
            : fetched with { Text = text.ReplaceLineEndings("\n"), PublishedOn = Date(Text(reply.Json, "JDATE")), PublishedOnSource = PublicationSource.Metadata };
    }

    private static string? Refusal(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return DocumentProblems.NoMainText;
        return text.Length > ReadTextItem.MaxTextLength ? DocumentProblems.TextTooLong : null;
    }

    private static PartialDate? Date(string? text) =>
        DateOnly.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? new PartialDate(day.Year, day.Month, day.Day) : null;

    private static PageFetch Without(string problem, bool retryable) => new(null, null, null, null, null, problem, retryable);

    private static string? Text(JsonElement of, string name) =>
        of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private async Task<Reply> AskAsync(string operation, Func<string, object> body, CancellationToken ct)
    {
        if (TimeOnly.FromDateTime(Now.DateTime) is var now && (now < Hours.Opens || now >= Hours.Closes)) return Failed(JudgmentProblems.SourceClosed);
        var first = await Current(but: null).WaitAsync(ct).ConfigureAwait(false);
        var reply = await AskWithAsync(first).ConfigureAwait(false);
        if (first.Token is null || reply.Problem != JudgmentProblems.AccountRefused) return reply;
        var next = await Current(but: first).WaitAsync(ct).ConfigureAwait(false);
        reply = await AskWithAsync(next).ConfigureAwait(false);
        if (reply.Problem == JudgmentProblems.AccountRefused) _ = Current(but: next, instead: Task.FromResult(Refused()));
        return reply;

        Task<Reply> AskWithAsync(Grant with) => with.Token is { } token ? PostAsync(operation, body(token), ct) : Task.FromResult(Failed(with.Problem!));
    }

    private Grant Refused() => new(null, JudgmentProblems.AccountRefused, clock.GetUtcNow() + RefusedFor);

    private Task<Grant> Current(Grant? but, Task<Grant>? instead = null)
    {
        gate.Wait();
        try
        {
            var serves = !granted.IsCompleted || (granted is { IsCompletedSuccessfully: true, Result: var held } && held != but && clock.GetUtcNow() < held.Until);
            return serves ? granted : granted = instead ?? Task.Run(AuthenticateAsync);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<Grant> AuthenticateAsync()
    {
        var asked = clock.GetUtcNow();
        var reply = await PostAsync("Auth", new { user = settings.User, password = settings.Password }, CancellationToken.None).ConfigureAwait(false);
        if (reply.Problem == JudgmentProblems.AccountRefused) return Refused();
        if (Text(reply.Json, "Token") is { Length: > 0 } text) return new(text, null, asked + TokenKept);
        return new(null, reply.Problem is null or JudgmentProblems.Withdrawn ? JudgmentProblems.AnswerUnreadable : reply.Problem, asked);
    }

    private static Reply Failed(string problem, bool retryable = true) => new(default, null, problem, retryable);

    private async Task<Reply> PostAsync(string operation, object body, CancellationToken ct)
    {
        try
        {
            using var answer = await http.PostAsJsonAsync(operation, body, JsonSerializerOptions.Default, ct).ConfigureAwait(false);
            return Read(await answer.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false), (int)answer.StatusCode, answer.IsSuccessStatusCode);
        }
        catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            return Failed(DocumentProblems.TooLarge, retryable: false);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return Failed(DocumentProblems.Unreachable);
        }
    }

    private static Reply Read(byte[] body, int status, bool success)
    {
        JsonElement? json;
        try
        {
            json = JsonSerializer.Deserialize<JsonElement>(body);
        }
        catch (JsonException)
        {
            json = null;
        }
        if (json is { } read && Text(read, "error") is { } error) return SaidError(error);
        if (!success) return Failed(DocumentProblems.HttpStatus(status));
        return json is { } answer ? new Reply(answer, Convert.ToHexStringLower(SHA256.HashData(body))) : Failed(JudgmentProblems.AnswerUnreadable);
    }

    private static Reply SaidError(string error)
    {
        if (error.StartsWith(NoSuchJudgment, StringComparison.Ordinal)) return Failed(JudgmentProblems.Withdrawn, retryable: false);
        return Failed(error.StartsWith(RefusedAccount, StringComparison.Ordinal) ? JudgmentProblems.AccountRefused : JudgmentProblems.AnswerUnreadable);
    }
}
