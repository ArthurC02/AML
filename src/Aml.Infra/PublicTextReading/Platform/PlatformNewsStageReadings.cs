using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Infra.Platform;
using static Aml.Infra.Platform.PlatformAnswer;

namespace Aml.Infra.PublicTextReading.Platform;

public sealed class PlatformNewsStageReadings(PlatformCall platform, Func<string, string, bool> knownCode, Action<int, int?, TimeSpan>? observe = null) : INewsStageReadings
{
    public const string HttpClientName = "aml-platform";

    public const string ReadText = "readText";

    private static readonly PlatformOperation Operation = new(ReadText);

    public async IAsyncEnumerable<(string ReadingKey, NewsReading Reading)> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, [EnumeratorCancellation] CancellationToken ct)
    {
        using var overall = new CancellationTokenSource(platform.Timeout, platform.Clock);
        var (notHeld, notRead, given) = (new List<NewsStageRequest>(), new List<string>(), 0);
        var read = Asked(requests).Concat(Asked(notHeld)).Select(x => (x.Request.ReadingKey, Reading: Reading(x.Request, x.Line))).Where(x => x.Reading is not null);
        await foreach (var (key, reading) in read.ConfigureAwait(false))
        {
            given++;
            yield return (key, reading!);
        }
        if (given < requests.Count) throw new PlatformUnavailableException(notRead.FirstOrDefault() ?? "The platform left items unanswered.");

        IAsyncEnumerable<(NewsStageRequest Request, ReadTextLine Line)> Asked(IReadOnlyList<NewsStageRequest> all) =>
            Parts(all).ToAsyncEnumerable().SelectMany(part => PartAsync(part, asOf, overall.Token, ct));

        NewsReading? Reading(NewsStageRequest request, ReadTextLine line)
        {
            if (Refusal(request, line) is not { } refusal) return new(line.Reading, line.Digests);
            if (line.Problem == ReadTextProblem.PageNotHeld && request.Pages is not null) notHeld.Add(request with { Pages = null });
            else notRead.Add(refusal);
            return null;
        }
    }

    private IAsyncEnumerable<(NewsStageRequest Request, ReadTextLine Line)> PartAsync(List<(NewsStageRequest Request, ReadTextItem Item)> part, DateOnly asOf, CancellationToken overall, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new ReadTextRequest([.. part.Select(p => p.Item)], asOf), PlatformJson.Outbound);
        var asked = new LinesAsked("v1/readings", body, [.. Enumerable.Range(0, part.Count).Select(N)]);
        return new AnswerLines<ReadTextLine>(Operation, asked, line => line.Item)
            .ReadAsync(platform, observe is null ? null : (status, elapsed) => observe(part.Count, status, elapsed), overall, ct)
            .Select(line => (part[int.Parse(line.Item, CultureInfo.InvariantCulture)].Request, line));
    }

    private static IEnumerable<List<(NewsStageRequest Request, ReadTextItem Item)>> Parts(IEnumerable<NewsStageRequest> requests)
    {
        var (part, items, bytes) = (0, 0, 0L);
        return requests.Select(r => (Request: r, Item: Item(r))).GroupBy(x => PartOf(x.Item)).Select(ofPart => ofPart.ToList());

        int PartOf(ReadTextItem item)
        {
            var size = JsonSerializer.SerializeToUtf8Bytes(item, PlatformJson.Outbound).LongLength;
            if (items == ReadTextRequest.MaxItems || bytes + size > ReadTextRequest.MaxBytes) (part, items, bytes) = (part + 1, 0, 0);
            (items, bytes) = (items + 1, bytes + size);
            return part;
        }
    }

    private static ReadTextItem Item(NewsStageRequest request) => new([.. request.Texts.Select((text, t) => AskedTextOf(request, text, t))], [.. request.Names],
        request.PublishedOn is { } dates && dates.Any(d => d is not null) ? [.. dates] : null, request.DigestOnly ? true : null);

    private static AskedText AskedTextOf(NewsStageRequest request, string text, int t) =>
        request.Pages?[t] is { } page ? new(DocumentId: page.ToString(), TextHash: DocumentRecord.TextHash(text)) : new(text);

    private string? Refusal(NewsStageRequest request, ReadTextLine line)
    {
        if (line.Problem is { } problem) return $"The platform did not read an item: {EnumCodes.Code(problem)}.";
        if (line.Digests?.Count != request.Texts.Count) return $"The platform answered {line.Digests?.Count ?? 0} digests for the {request.Texts.Count} texts of item {line.Item}.";
        return Unfaithful(request, line, line.Digests) is { } at ? Refused(Operation.Name, at).Message : null;
    }

    private string? Unfaithful(NewsStageRequest request, ReadTextLine line, IReadOnlyList<NewsDigestReading> digests)
    {
        if ((line.Reading is null) != request.DigestOnly) return "$.reading";
        return (line.Reading is not { } r ? null : new StageFaithfulness(request.Texts, knownCode).Unfaithful(new(r.Basis, "$.reading.basis"), new(r.ReasonCodes, "$.reading.reasonCodes"),
                new(r.StageReaders, "$.reading.stageReaders")))
            ?? digests.Select((digest, t) => Unfaithful(digest, TextFolding.ForReading(request.Texts[t]), $"$.digests[{N(t)}]")).FirstOrDefault(path => path is not null);
    }

    private static string? Unfaithful(NewsDigestReading digest, string text, string at) =>
        digest.People.Select((person, i) => PersonUnfaithful(person, text, $"{at}.people[{N(i)}]")).FirstOrDefault(path => path is not null)
        ?? ReadingFaithfulness.EventsUnfaithful(digest.Events, text, $"{at}.events") ?? ReadingFaithfulness.ModelUnfaithful(digest.Model, text, $"{at}.model")
        ?? ReadingFaithfulness.FactsUnfaithful(digest.ArticleFacts, text, $"{at}.articleFacts");

    private static string? PersonUnfaithful(NewsPerson person, string text, string at)
    {
        if (!ReadingFaithfulness.Written(person.Name, text)) return $"{at}.name";
        return person.Mentions < 1 ? $"{at}.mentions" : null;
    }
}
