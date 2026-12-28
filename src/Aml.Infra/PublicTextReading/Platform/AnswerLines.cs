using System.Runtime.CompilerServices;
using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.SharedKernel;
using Aml.Infra.Platform;

namespace Aml.Infra.PublicTextReading.Platform;

internal sealed record LinesAsked(string Path, string Body, IReadOnlyCollection<string> Keys);

internal sealed class AnswerLines<TLine>(PlatformOperation operation, LinesAsked asked, Func<TLine, string> keyOf) where TLine : class
{
    private readonly HashSet<string> keys = [.. asked.Keys], unanswered = [.. asked.Keys];

    public async IAsyncEnumerable<TLine> ReadAsync(PlatformCall platform, Action<int?, TimeSpan>? observe, CancellationToken overall, [EnumeratorCancellation] CancellationToken ct)
    {
        using var idle = new CancellationTokenSource(PlatformDocuments.IdleBound, platform.Clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, overall, idle.Token);
        using var message = PlatformCall.Request(HttpMethod.Post, asked.Path, asked.Body);
        using var observation = new PlatformCall.Observation(platform.Clock, observe);
        using var response = await platform.SendStreamedAsync(message, GetDocumentsRequest.MediaType, observation, linked.Token, ct).ConfigureAwait(false);
        using var reader = new StreamReader(await ReadingAsync(() => response.Content.ReadAsStreamAsync(linked.Token), ct).ConfigureAwait(false), System.Text.Encoding.UTF8);
        var lines = LinesAsync(reader, idle, linked.Token, ct).TakeWhile(line => !line.Ended).Where(line => line.Line is not null).Select(line => line.Line!);
        await foreach (var line in lines.ConfigureAwait(false)) yield return line;
    }

    private async IAsyncEnumerable<(bool Ended, TLine? Line)> LinesAsync(StreamReader reader, CancellationTokenSource idle, CancellationToken bounded,
        [EnumeratorCancellation] CancellationToken ct)
    {
        while (true)
        {
            idle.CancelAfter(PlatformDocuments.IdleBound);
            var text = await ReadingAsync(() => reader.ReadLineAsync(bounded).AsTask(), ct).ConfigureAwait(false);
            idle.CancelAfter(Timeout.InfiniteTimeSpan);
            yield return Line(text);
        }
    }

    private static async Task<T> ReadingAsync<T>(Func<Task<T>> read, CancellationToken ct)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is IOException or HttpRequestException or OperationCanceledException)
        {
            throw new PlatformUnavailableException("The platform's answer was cut off or did not go on within its bounds.", e);
        }
    }

    private (bool Ended, TLine? Line) Line(string? text)
    {
        using var line = PlatformCall.Json(text ?? throw new PlatformUnavailableException("The platform's answer ended before its last line."));
        if (Holds(line, "end"))
        {
            RequireEnd(PlatformAnswer.Read<LinesEnd>(line, operation));
            return (true, null);
        }
        if (Holds(line, "waiting"))
        {
            RequireHeartbeat(PlatformAnswer.Read<LinesWaiting>(line, operation));
            return (false, null);
        }
        return (false, Asked(PlatformAnswer.Read<TLine>(line, operation)));
    }

    private static bool Holds(JsonDocument line, string property) => line.RootElement.ValueKind == JsonValueKind.Object && line.RootElement.TryGetProperty(property, out _);

    private void RequireEnd(LinesEnd end)
    {
        if (!end.End || end.Complete != (end.Pending.Count == 0)) throw new PlatformUnavailableException("The platform's last line contradicts itself: its end or its complete is not what its pending says.");
        if (end.Pending.Count != unanswered.Count || !unanswered.SetEquals(end.Pending))
            throw new PlatformUnavailableException("The platform's last line does not name all that was asked for and not answered.");
    }

    private void RequireHeartbeat(LinesWaiting beat)
    {
        if (!beat.Waiting.All(unanswered.Contains)) throw new PlatformUnavailableException("The platform's heartbeat names what was not asked for or is already answered.");
    }

    private TLine Asked(TLine line)
    {
        if (!keys.Contains(keyOf(line))) throw new PlatformUnavailableException($"The platform's {operation.Name} answered what was not asked for.");
        return unanswered.Remove(keyOf(line)) ? line : throw new PlatformUnavailableException($"The platform's {operation.Name} answered the same twice.");
    }
}
