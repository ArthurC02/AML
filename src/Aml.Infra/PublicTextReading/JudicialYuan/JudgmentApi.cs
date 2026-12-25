using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.JudicialYuan;

/// <summary>The Judicial Yuan's judgment API: Auth, JList and JDoc as its specification has them
/// (external-sources.md#court-judgments-source-1). No text of an answer, and nothing of the account, is in a message or a log.</summary>
/// <param name="http">Made by <see cref="Configure"/> over <see cref="Handler"/>.</param>
public sealed class JudgmentApi(HttpClient http, JudgmentApiSettings settings, TimeProvider clock) : IPublicJudgments, IDisposable
{
    public const string HttpClientName = "aml-judgments";

    /// <summary>Changes are listed seven days after they were made.</summary>
    private const int ListedAfterDays = 7;

    private const string RefusedAccount = "驗證失敗";
    private const string NoSuchJudgment = "查無資料";

    /// <summary>The published hours are 00:00 to 06:00: a margin at both ends for a clock that differs.</summary>
    private static readonly (TimeOnly Opens, TimeOnly Closes) Hours = (new(0, 5), new(5, 55));

    private static readonly TimeSpan Taipei = TimeSpan.FromHours(8);

    /// <summary>A token holds for six hours.</summary>
    private static readonly TimeSpan TokenKept = TimeSpan.FromHours(5.5);

    /// <summary>How long a refused account is not tried again: every queued judgment would, and the source may lock it.</summary>
    public static readonly TimeSpan RefusedFor = TimeSpan.FromHours(1);

    /// <summary>What Auth answered, and until when it is not asked again: a token, or why there is none.</summary>
    private sealed record Grant(string? Token, string? Problem, DateTimeOffset Until);

    private sealed record Reply(JsonElement Json, string? Hash, string? Problem = null, bool Transient = true);

    private readonly SemaphoreSlim gate = new(1, 1);
    private Task<Grant> granted = Task.FromResult(new Grant(null, null, DateTimeOffset.MinValue));

    public void Dispose() => gate.Dispose();

    /// <summary>No redirect is followed, which would hand the account on.</summary>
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

    /// <summary>The page of the public judgment search. Its form is not in the API's specification.</summary>
    public string AddressOf(JudgmentId id) =>
        PageUrl.Read($"https://judgment.judicial.gov.tw/FJUD/data.aspx?ty=JD&id={Uri.EscapeDataString(id.Value)}").Canonical ?? throw new InvalidOperationException("A judgment's address is no URL.");

    private DateTimeOffset Now => clock.GetUtcNow().ToOffset(Taipei);

    public async Task<JudgmentChanges> ChangedAsync(CancellationToken ct)
    {
        var listedNow = DateOnly.FromDateTime(Now.DateTime).AddDays(-ListedAfterDays);
        var reply = await AskAsync("JList", t => new { token = t }, ct).ConfigureAwait(false);
        // Of a list, no data is an empty one.
        if (reply.Problem is { } problem && problem != JudgmentProblems.Withdrawn) return new([], problem);
        return (reply.Problem is null ? Days(reply.Json) : []) is { } days ? new(days, AskedFor: listedNow) : new([], JudgmentProblems.AnswerUnreadable);
    }

    private static ChangedDay Day(DateOnly day, IReadOnlyList<string> ids) => new(day, new(day.AddDays(1), TimeOnly.MinValue, Taipei), ids);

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

    public async Task<PageFetch> FetchAsync(JudgmentId id, CancellationToken ct)
    {
        var reply = await AskAsync("JDoc", t => new { token = t, j = id.Value }, ct).ConfigureAwait(false);
        if (reply.Problem is { } problem) return Without(problem, reply.Transient);
        if (!JudgmentId.TryParse(Text(reply.Json, "JID"), out var given) || given != id || !reply.Json.TryGetProperty("JFULLX", out var full) || Text(full, "JFULLCONTENT") is not { } text)
            return Without(JudgmentProblems.AnswerUnreadable, transient: true);
        // The PDF and the attachments are not fetched: the specification gives the full text beside them.
        var refused = string.IsNullOrWhiteSpace(text) ? PageProblems.NoMainText : text.Length > ReadTextItem.MaxTextLength ? PageProblems.TextTooLong : null;
        var fetched = new PageFetch(AddressOf(id), "application/json", reply.Hash, Text(reply.Json, "JTITLE"), Text: null, refused);
        return refused is not null ? fetched
            : fetched with { Text = text.ReplaceLineEndings("\n"), PublishedOn = Date(Text(reply.Json, "JDATE")), PublishedOnSource = PublicationSource.Metadata };
    }

    private static PartialDate? Date(string? text) =>
        DateOnly.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? new PartialDate(day.Year, day.Month, day.Day) : null;

    private static PageFetch Without(string problem, bool transient) => new(null, null, null, null, null, problem, transient);

    private static string? Text(JsonElement of, string name) =>
        of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private async Task<Reply> AskAsync(string operation, Func<string, object> body, CancellationToken ct)
    {
        if (TimeOnly.FromDateTime(Now.DateTime) is var now && (now < Hours.Opens || now >= Hours.Closes)) return Failed(JudgmentProblems.SourceClosed);
        var first = await Current(but: null).WaitAsync(ct).ConfigureAwait(false);
        var reply = await AskWithAsync(first).ConfigureAwait(false);
        if (first.Token is null || reply.Problem != JudgmentProblems.AccountRefused) return reply;
        // A token can end before its time; the refusal of the next one is the account's.
        var next = await Current(but: first).WaitAsync(ct).ConfigureAwait(false);
        reply = await AskWithAsync(next).ConfigureAwait(false);
        if (reply.Problem == JudgmentProblems.AccountRefused) _ = Current(but: next, instead: Task.FromResult(Refused()));
        return reply;

        Task<Reply> AskWithAsync(Grant with) => with.Token is { } token ? PostAsync(operation, body(token), ct) : Task.FromResult(Failed(with.Problem!));
    }

    private Grant Refused() => new(null, JudgmentProblems.AccountRefused, clock.GetUtcNow() + RefusedFor);

    /// <summary>One request to Auth for all who wait, however many, so that a wrong password is tried once.</summary>
    /// <param name="but">One that no longer serves.</param>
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

    // Under no caller's cancellation, as others wait for it too: the client's own time limit ends it.
    private async Task<Grant> AuthenticateAsync()
    {
        var asked = clock.GetUtcNow();
        var reply = await PostAsync("Auth", new { user = settings.User, password = settings.Password }, CancellationToken.None).ConfigureAwait(false);
        if (reply.Problem == JudgmentProblems.AccountRefused) return Refused();
        return Text(reply.Json, "Token") is { Length: > 0 } text ? new(text, null, asked + TokenKept)
            : new(null, reply.Problem is null or JudgmentProblems.Withdrawn ? JudgmentProblems.AnswerUnreadable : reply.Problem, asked);
    }

    private static Reply Failed(string problem, bool transient = true) => new(default, null, problem, transient);

    private async Task<Reply> PostAsync(string operation, object body, CancellationToken ct)
    {
        try
        {
            using var answer = await http.PostAsJsonAsync(operation, body, JsonSerializerOptions.Default, ct).ConfigureAwait(false);
            return Read(await answer.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false), (int)answer.StatusCode, answer.IsSuccessStatusCode);
        }
        catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            return Failed(PageProblems.TooLarge, transient: false);
        }
        // A cancellation the caller did not ask for is the client's own time limit.
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return Failed(PageProblems.Unreachable);
        }
    }

    // The specification gives the error's text and no status for it, so the text is read whatever the status.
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
        return json is { } read && Text(read, "error") is { } error
            ? error.StartsWith(NoSuchJudgment, StringComparison.Ordinal) ? Failed(JudgmentProblems.Withdrawn, transient: false)
                : Failed(error.StartsWith(RefusedAccount, StringComparison.Ordinal) ? JudgmentProblems.AccountRefused : JudgmentProblems.AnswerUnreadable)
            : !success ? Failed(PageProblems.HttpStatus(status))
            : json is { } answer ? new Reply(answer, Convert.ToHexStringLower(SHA256.HashData(body)))
            : Failed(JudgmentProblems.AnswerUnreadable);
    }
}
